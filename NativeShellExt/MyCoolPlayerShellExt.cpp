#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <shellapi.h>

#include <algorithm>
#include <atomic>
#include <cstdint>
#include <cwctype>
#include <new>
#include <string>
#include <string_view>
#include <vector>

#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "uuid.lib")
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "gdi32.lib")

namespace
{
    // {E4C8A9D1-7B3F-4E2A-9C51-8F2D6A1B4E90}
    constexpr CLSID CLSID_MyCoolPlayerShellExt =
        { 0xe4c8a9d1, 0x7b3f, 0x4e2a, { 0x9c, 0x51, 0x8f, 0x2d, 0x6a, 0x1b, 0x4e, 0x90 } };

    constexpr wchar_t kRegConfigSubKey[] = L"Software\\MyCoolPlayer\\ShellExt";
    constexpr wchar_t kMenuTextPlay[]    = L"MyCoolPlayer ile oynat";
    constexpr wchar_t kMenuTextEnqueue[] = L"MyCoolPlayer listesine ekle";
    constexpr char    kVerbPlayA[]       = "mcp_play";
    constexpr char    kVerbEnqueueA[]    = "mcp_enqueue";
    constexpr wchar_t kVerbPlayW[]       = L"mcp_play";
    constexpr wchar_t kVerbEnqueueW[]    = L"mcp_enqueue";

    constexpr UINT kCmdPlay    = 0;
    constexpr UINT kCmdEnqueue = 1;
    constexpr UINT kCmdCount   = 2;

    std::atomic<LONG> g_dllRefCount{ 0 };
    HINSTANCE g_hInstance = nullptr;

    const std::vector<std::wstring_view>& GetExcludedPlaylistExtensions()
    {
        static const std::vector<std::wstring_view> sorted = []()
        {
            std::vector<std::wstring_view> v = {
                L".m3u", L".m3u8", L".pls", L".dpl", L".mcppl", L".cue",
                L".asx", L".wpl", L".xspf", L".mpcpl", L".fpl",
                L".aimppl", L".aimppl4", L".zpl", L".b4s"
            };
            std::sort(v.begin(), v.end());
            return v;
        }();
        return sorted;
    }

    // Mirrors FormatCatalog.cs (all supported audio + video container extensions, excluding playlists)
    const std::vector<std::wstring_view>& GetSupportedMediaExtensions()
    {
        static const std::vector<std::wstring_view> sorted = []()
        {
            std::vector<std::wstring_view> v = {
                // Tracker, Keygen & Demoscene Modules (OpenMPT)
                L".xm", L".oxm", L".it", L".s3m", L".mod", L".mo3", L".mtm", L".mptm", L".umx",
                L".med", L".mmd0", L".mmd1", L".mmd2", L".mmd3", L".okt", L".mt2", L".dbm",
                L".digi", L".669", L".c67", L".far", L".ult", L".j2b", L".ptm", L".psm", L".amf",
                L".stm", L".gdm", L".plm", L".dtm", L".sfx", L".sfx2", L".symmod", L".dmf", L".dsm", L".mdl",

                // Console & Home Computer Hardware Sound Chips
                L".spc", L".sid", L".psid", L".rsid", L".ym", L".nsf", L".nsfe", L".gbs",
                L".vgm", L".vgz", L".gym", L".ay", L".hes", L".kss", L".sap",

                // Exotic & Demoscene (V2M, Amiga Synth, Atari 68000, AdLib OPL2/OPL3)
                L".v2m", L".fc", L".fc14", L".fc13", L".ahx", L".thx", L".hvl",
                L".bp", L".bp2", L".bp3", L".sc68", L".sndh", L".d00", L".rad",
                L".hsc", L".hsp", L".amd", L".imf", L".wlf", L".adlib", L".dro",
                L".raw", L".rac", L".cmf", L".lds", L".laa", L".sci", L".rol",
                L".a2m", L".a2t", L".sat", L".sa2", L".hsq", L".sqx", L".sdb",
                L".agd", L".ha2", L".rix", L".mkf", L".adl", L".sop", L".fmk",
                L".xms", L".dfm", L".cff", L".dmo", L".sng", L".mtk", L".mtr",
                L".mad", L".xad", L".bmf", L".bam", L".ksm", L".mkj", L".plx",
                L".m", L".xsm", L".pis", L".msc", L".jbm", L".got", L".wm",
                L".mdy", L".ims", L".mdi",

                // MIDI, Karaoke & Game Sequencers
                L".mid", L".midi", L".kar", L".rmi", L".xmi", L".mus",

                // Amateur Radio & Telecom Speech
                L".c2", L".amr", L".awb", L".3gp", L".3gpp", L".gsm", L".spx",

                // Lossless / Studio
                L".flac", L".wav", L".aiff", L".aif", L".alac", L".ape", L".wv", L".tta", L".dsf", L".dff",

                // Digital Streams & Video Containers
                L".ogg", L".oga", L".opus", L".mp3", L".m4a", L".aac", L".wma", L".mp2",
                L".weba", L".webm", L".mp4", L".m4v", L".mkv", L".flv", L".ts", L".m2ts",
                L".mts", L".avi", L".mov", L".wmv", L".mpg", L".mpeg", L".vob", L".ogv",
                L".divx", L".mka", L".mpc", L".ac3", L".dts"
            };
            std::sort(v.begin(), v.end());
            v.erase(std::unique(v.begin(), v.end()), v.end());
            return v;
        }();
        return sorted;
    }

    std::wstring ExtractLowerExtension(const std::wstring& path)
    {
        const size_t slash = path.find_last_of(L"\\/");
        const size_t dot = path.find_last_of(L'.');
        if (dot == std::wstring::npos || (slash != std::wstring::npos && dot < slash))
            return {};

        std::wstring ext = path.substr(dot);
        for (wchar_t& ch : ext)
            ch = static_cast<wchar_t>(std::towlower(ch));
        return ext;
    }

    bool IsExcludedPlaylistExt(const std::wstring& lowerExt)
    {
        if (lowerExt.empty()) return false;
        const auto& exts = GetExcludedPlaylistExtensions();
        return std::binary_search(exts.begin(), exts.end(), std::wstring_view(lowerExt));
    }

    bool IsSupportedMediaExt(const std::wstring& lowerExt)
    {
        if (lowerExt.empty()) return false;
        const auto& exts = GetSupportedMediaExtensions();
        return std::binary_search(exts.begin(), exts.end(), std::wstring_view(lowerExt));
    }

    std::wstring ReadHkcuStringValue(const wchar_t* subKey, const wchar_t* valueName)
    {
        DWORD sizeBytes = 0;
        LONG rc = RegGetValueW(HKEY_CURRENT_USER, subKey, valueName, RRF_RT_REG_SZ, nullptr, nullptr, &sizeBytes);
        if (rc != ERROR_SUCCESS || sizeBytes <= sizeof(wchar_t))
            return {};

        std::wstring buf(sizeBytes / sizeof(wchar_t), L'\0');
        rc = RegGetValueW(HKEY_CURRENT_USER, subKey, valueName, RRF_RT_REG_SZ, nullptr, buf.data(), &sizeBytes);
        if (rc != ERROR_SUCCESS)
            return {};

        while (!buf.empty() && buf.back() == L'\0')
            buf.pop_back();
        return buf;
    }

    std::wstring GetDirectoryOfPath(const std::wstring& path)
    {
        const size_t pos = path.find_last_of(L"\\/");
        return pos == std::wstring::npos ? std::wstring() : path.substr(0, pos);
    }

    std::wstring ResolveAppExePath()
    {
        std::wstring fromReg = ReadHkcuStringValue(kRegConfigSubKey, L"AppExePath");
        if (!fromReg.empty() && GetFileAttributesW(fromReg.c_str()) != INVALID_FILE_ATTRIBUTES)
            return fromReg;

        wchar_t modPath[MAX_PATH * 2]{};
        if (g_hInstance && GetModuleFileNameW(g_hInstance, modPath, static_cast<DWORD>(std::size(modPath))) > 0)
        {
            std::wstring dir = GetDirectoryOfPath(modPath);
            for (int up = 0; up < 3 && !dir.empty(); ++up)
            {
                std::wstring candidate = dir + L"\\MyCoolPlayer.exe";
                if (GetFileAttributesW(candidate.c_str()) != INVALID_FILE_ATTRIBUTES)
                    return candidate;
                dir = GetDirectoryOfPath(dir);
            }
        }
        return fromReg;
    }

    std::string WideToUtf8(const std::wstring& wide)
    {
        if (wide.empty()) return {};
        int needed = WideCharToMultiByte(CP_UTF8, 0, wide.data(), static_cast<int>(wide.size()), nullptr, 0, nullptr, nullptr);
        if (needed <= 0) return {};
        std::string utf8(static_cast<size_t>(needed), '\0');
        WideCharToMultiByte(CP_UTF8, 0, wide.data(), static_cast<int>(wide.size()), utf8.data(), needed, nullptr, nullptr);
        return utf8;
    }

    void AppendJsonEscapedUtf8(std::string& out, const std::string& utf8)
    {
        out.push_back('"');
        for (unsigned char c : utf8)
        {
            switch (c)
            {
                case '"':  out.append("\\\""); break;
                case '\\': out.append("\\\\"); break;
                case '\b': out.append("\\b"); break;
                case '\f': out.append("\\f"); break;
                case '\n': out.append("\\n"); break;
                case '\r': out.append("\\r"); break;
                case '\t': out.append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        char hex[7];
                        wsprintfA(hex, "\\u%04x", static_cast<unsigned int>(c));
                        out.append(hex);
                    }
                    else
                    {
                        out.push_back(static_cast<char>(c));
                    }
                    break;
            }
        }
        out.push_back('"');
    }

    std::string BuildCommandEnvelopeJsonUtf8(const char* action, const std::vector<std::wstring>& paths)
    {
        std::string json;
        json.reserve(96 + paths.size() * 72);
        json.append("{\"Action\":\"");
        json.append(action);
        json.append("\",\"Source\":\"shell\",\"Paths\":[");
        for (size_t i = 0; i < paths.size(); ++i)
        {
            if (i > 0) json.push_back(',');
            AppendJsonEscapedUtf8(json, WideToUtf8(paths[i]));
        }
        json.append("]}");
        return json;
    }

    bool TryWriteToPipeOnce(const std::wstring& fullPipePath, const std::string& payloadUtf8, DWORD busyWaitMs)
    {
        HANDLE hPipe = CreateFileW(
            fullPipePath.c_str(),
            GENERIC_WRITE,
            0,
            nullptr,
            OPEN_EXISTING,
            0,
            nullptr);

        if (hPipe == INVALID_HANDLE_VALUE && GetLastError() == ERROR_PIPE_BUSY)
        {
            if (WaitNamedPipeW(fullPipePath.c_str(), busyWaitMs))
            {
                hPipe = CreateFileW(
                    fullPipePath.c_str(),
                    GENERIC_WRITE,
                    0,
                    nullptr,
                    OPEN_EXISTING,
                    0,
                    nullptr);
            }
        }

        if (hPipe == INVALID_HANDLE_VALUE)
            return false;

        size_t totalWritten = 0;
        const size_t totalBytes = payloadUtf8.size();
        bool ok = true;
        while (totalWritten < totalBytes)
        {
            DWORD chunk = static_cast<DWORD>(std::min<size_t>(totalBytes - totalWritten, 65536));
            DWORD written = 0;
            if (!WriteFile(hPipe, payloadUtf8.data() + totalWritten, chunk, &written, nullptr) || written == 0)
            {
                ok = false;
                break;
            }
            totalWritten += written;
        }

        if (ok)
            FlushFileBuffers(hPipe);

        CloseHandle(hPipe);
        return ok;
    }

    struct ColdStartDeliveryJob
    {
        HMODULE pinnedModule = nullptr;
        std::wstring fullPipePath;
        std::string payloadUtf8;
    };

    DWORD WINAPI ColdStartPipeWorkerProc(LPVOID param)
    {
        ColdStartDeliveryJob* job = static_cast<ColdStartDeliveryJob*>(param);
        HMODULE hMod = job ? job->pinnedModule : nullptr;

        if (job)
        {
            const ULONGLONG startMs = GetTickCount64();
            constexpr ULONGLONG kMaxWaitMs = 12000;
            while (GetTickCount64() - startMs < kMaxWaitMs)
            {
                if (TryWriteToPipeOnce(job->fullPipePath, job->payloadUtf8, 400))
                    break;
                WaitNamedPipeW(job->fullPipePath.c_str(), 180);
                Sleep(90);
            }
            delete job;
        }

        g_dllRefCount.fetch_sub(1, std::memory_order_acq_rel);
        if (hMod)
            FreeLibraryAndExitThread(hMod, 0);
        return 0;
    }

    bool LaunchAppProcess(const std::wstring& exePath)
    {
        if (exePath.empty()) return false;
        std::wstring workDir = GetDirectoryOfPath(exePath);
        std::wstring cmdLine = L"\"" + exePath + L"\"";

        STARTUPINFOW si{};
        si.cb = sizeof(si);
        PROCESS_INFORMATION pi{};

        BOOL ok = CreateProcessW(
            exePath.c_str(),
            cmdLine.data(),
            nullptr,
            nullptr,
            FALSE,
            0,
            nullptr,
            workDir.empty() ? nullptr : workDir.c_str(),
            &si,
            &pi);

        if (!ok) return false;
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return true;
    }

    HBITMAP IconToPargbBitmap(HICON hIcon, int size)
    {
        if (!hIcon || size <= 0) return nullptr;

        BITMAPINFO bmi{};
        bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        bmi.bmiHeader.biWidth = size;
        bmi.bmiHeader.biHeight = -size;
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        bmi.bmiHeader.biCompression = BI_RGB;

        void* bits = nullptr;
        HDC hScreenDc = GetDC(nullptr);
        if (!hScreenDc) return nullptr;

        HBITMAP hDib = CreateDIBSection(hScreenDc, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (!hDib || !bits)
        {
            ReleaseDC(nullptr, hScreenDc);
            if (hDib) DeleteObject(hDib);
            return nullptr;
        }

        ZeroMemory(bits, static_cast<size_t>(size) * static_cast<size_t>(size) * 4);

        ICONINFO ii{};
        bool extracted = false;
        if (GetIconInfo(hIcon, &ii))
        {
            if (ii.hbmColor)
            {
                BITMAP bm{};
                if (GetObjectW(ii.hbmColor, sizeof(bm), &bm) > 0 && bm.bmWidth == size && bm.bmHeight == size)
                {
                    if (GetDIBits(hScreenDc, ii.hbmColor, 0, static_cast<UINT>(size), bits, &bmi, DIB_RGB_COLORS) == size)
                    {
                        uint32_t* px = static_cast<uint32_t*>(bits);
                        const size_t count = static_cast<size_t>(size) * static_cast<size_t>(size);
                        bool hasAlpha = false;
                        for (size_t i = 0; i < count; ++i)
                        {
                            if ((px[i] & 0xFF000000u) != 0) { hasAlpha = true; break; }
                        }

                        if (!hasAlpha && ii.hbmMask)
                        {
                            std::vector<uint32_t> maskPx(count, 0);
                            if (GetDIBits(hScreenDc, ii.hbmMask, 0, static_cast<UINT>(size), maskPx.data(), &bmi, DIB_RGB_COLORS) == size)
                            {
                                for (size_t i = 0; i < count; ++i)
                                {
                                    bool transparent = (maskPx[i] & 0x00FFFFFFu) != 0;
                                    px[i] = transparent ? 0u : (px[i] | 0xFF000000u);
                                }
                            }
                        }
                        else if (hasAlpha)
                        {
                            // Premultiply RGB by alpha for Explorer menu bitmaps
                            for (size_t i = 0; i < count; ++i)
                            {
                                uint32_t c = px[i];
                                uint32_t a = (c >> 24) & 0xFFu;
                                uint32_t r = (((c >> 16) & 0xFFu) * a + 127u) / 255u;
                                uint32_t g = (((c >> 8) & 0xFFu) * a + 127u) / 255u;
                                uint32_t b = ((c & 0xFFu) * a + 127u) / 255u;
                                px[i] = (a << 24) | (r << 16) | (g << 8) | b;
                            }
                        }
                        extracted = true;
                    }
                }
            }
            if (ii.hbmColor) DeleteObject(ii.hbmColor);
            if (ii.hbmMask) DeleteObject(ii.hbmMask);
        }

        if (!extracted)
        {
            HDC hMemDc = CreateCompatibleDC(hScreenDc);
            if (hMemDc)
            {
                HGDIOBJ oldObj = SelectObject(hMemDc, hDib);
                DrawIconEx(hMemDc, 0, 0, hIcon, size, size, 0, nullptr, DI_NORMAL);
                SelectObject(hMemDc, oldObj);
                DeleteDC(hMemDc);
            }
        }

        ReleaseDC(nullptr, hScreenDc);
        return hDib;
    }

    HBITMAP LoadMenuIconBitmap()
    {
        const int iconSize = std::max(16, GetSystemMetrics(SM_CXSMICON));
        std::wstring exePath = ResolveAppExePath();
        HICON hIcon = nullptr;

        if (!exePath.empty())
        {
            std::wstring dir = GetDirectoryOfPath(exePath);
            std::wstring icoCandidates[2] = {
                dir + L"\\icon.ico",
                dir + L"\\AppData\\icon.ico"
            };
            for (const auto& icoPath : icoCandidates)
            {
                if (GetFileAttributesW(icoPath.c_str()) != INVALID_FILE_ATTRIBUTES)
                {
                    hIcon = static_cast<HICON>(LoadImageW(nullptr, icoPath.c_str(), IMAGE_ICON, iconSize, iconSize, LR_LOADFROMFILE));
                    if (hIcon) break;
                }
            }

            if (!hIcon)
                ExtractIconExW(exePath.c_str(), 0, nullptr, &hIcon, 1);
        }

        if (!hIcon) return nullptr;
        HBITMAP hBmp = IconToPargbBitmap(hIcon, iconSize);
        DestroyIcon(hIcon);
        return hBmp;
    }

    class ContextMenuHandler final : public IShellExtInit, public IContextMenu
    {
    public:
        ContextMenuHandler()
        {
            g_dllRefCount.fetch_add(1, std::memory_order_relaxed);
        }

        ~ContextMenuHandler()
        {
            if (m_hMenuBitmap)
            {
                DeleteObject(m_hMenuBitmap);
                m_hMenuBitmap = nullptr;
            }
            g_dllRefCount.fetch_sub(1, std::memory_order_acq_rel);
        }

        // IUnknown
        IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
        {
            if (!ppv) return E_POINTER;
            *ppv = nullptr;
            if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IContextMenu))
                *ppv = static_cast<IContextMenu*>(this);
            else if (IsEqualIID(riid, IID_IShellExtInit))
                *ppv = static_cast<IShellExtInit*>(this);
            else
                return E_NOINTERFACE;

            AddRef();
            return S_OK;
        }

        IFACEMETHODIMP_(ULONG) AddRef() override
        {
            return static_cast<ULONG>(m_refCount.fetch_add(1, std::memory_order_relaxed) + 1);
        }

        IFACEMETHODIMP_(ULONG) Release() override
        {
            const LONG next = m_refCount.fetch_sub(1, std::memory_order_acq_rel) - 1;
            if (next == 0)
                delete this;
            return static_cast<ULONG>(next);
        }

        // IShellExtInit
        IFACEMETHODIMP Initialize(PCIDLIST_ABSOLUTE, IDataObject* pDataObj, HKEY) override
        {
            m_paths.clear();
            if (!pDataObj) return E_INVALIDARG;

            FORMATETC fmt{};
            fmt.cfFormat = CF_HDROP;
            fmt.ptd = nullptr;
            fmt.dwAspect = DVASPECT_CONTENT;
            fmt.lindex = -1;
            fmt.tymed = TYMED_HGLOBAL;

            STGMEDIUM stm{};
            if (FAILED(pDataObj->GetData(&fmt, &stm)))
                return E_INVALIDARG;

            HDROP hDrop = static_cast<HDROP>(GlobalLock(stm.hGlobal));
            if (hDrop)
            {
                const UINT count = DragQueryFileW(hDrop, 0xFFFFFFFFu, nullptr, 0);
                m_paths.reserve(count);

                for (UINT i = 0; i < count; ++i)
                {
                    const UINT len = DragQueryFileW(hDrop, i, nullptr, 0);
                    if (len == 0) continue;

                    std::wstring path(len + 1, L'\0');
                    const UINT copied = DragQueryFileW(hDrop, i, path.data(), len + 1);
                    if (copied == 0) continue;
                    path.resize(copied);

                    const DWORD attrs = GetFileAttributesW(path.c_str());
                    if (attrs == INVALID_FILE_ATTRIBUTES)
                        continue;

                    if ((attrs & FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        m_paths.push_back(std::move(path));
                        continue;
                    }

                    const std::wstring lowerExt = ExtractLowerExtension(path);
                    if (IsExcludedPlaylistExt(lowerExt))
                        continue;

                    if (IsSupportedMediaExt(lowerExt))
                        m_paths.push_back(std::move(path));
                }

                GlobalUnlock(stm.hGlobal);
            }

            ReleaseStgMedium(&stm);
            return S_OK;
        }

        // IContextMenu
        IFACEMETHODIMP QueryContextMenu(HMENU hMenu, UINT indexMenu, UINT idCmdFirst, UINT idCmdLast, UINT uFlags) override
        {
            if ((uFlags & CMF_DEFAULTONLY) != 0)
                return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 0);

            if (m_paths.empty())
                return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 0);

            if (idCmdFirst + kCmdCount - 1 > idCmdLast)
                return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 0);

            if (!m_hMenuBitmap)
                m_hMenuBitmap = LoadMenuIconBitmap();

            MENUITEMINFOW miiPlay{};
            miiPlay.cbSize = sizeof(miiPlay);
            miiPlay.fMask = MIIM_ID | MIIM_STRING | MIIM_FTYPE | (m_hMenuBitmap ? MIIM_BITMAP : 0);
            miiPlay.fType = MFT_STRING;
            miiPlay.wID = idCmdFirst + kCmdPlay;
            miiPlay.dwTypeData = const_cast<LPWSTR>(kMenuTextPlay);
            miiPlay.hbmpItem = m_hMenuBitmap;

            if (!InsertMenuItemW(hMenu, indexMenu, TRUE, &miiPlay))
                return HRESULT_FROM_WIN32(GetLastError());

            MENUITEMINFOW miiEnqueue{};
            miiEnqueue.cbSize = sizeof(miiEnqueue);
            miiEnqueue.fMask = MIIM_ID | MIIM_STRING | MIIM_FTYPE | (m_hMenuBitmap ? MIIM_BITMAP : 0);
            miiEnqueue.fType = MFT_STRING;
            miiEnqueue.wID = idCmdFirst + kCmdEnqueue;
            miiEnqueue.dwTypeData = const_cast<LPWSTR>(kMenuTextEnqueue);
            miiEnqueue.hbmpItem = m_hMenuBitmap;

            if (!InsertMenuItemW(hMenu, indexMenu + 1, TRUE, &miiEnqueue))
                return HRESULT_FROM_WIN32(GetLastError());

            return MAKE_HRESULT(SEVERITY_SUCCESS, 0, kCmdCount);
        }

        IFACEMETHODIMP InvokeCommand(CMINVOKECOMMANDINFO* pici) override
        {
            if (!pici) return E_INVALIDARG;
            if (m_paths.empty()) return S_OK;

            UINT cmdOffset = UINT_MAX;
            const bool isEx = pici->cbSize >= sizeof(CMINVOKECOMMANDINFOEX);
            const bool isUnicode = isEx && ((pici->fMask & CMIC_MASK_UNICODE) != 0);

            if (isUnicode)
            {
                auto* piciEx = reinterpret_cast<CMINVOKECOMMANDINFOEX*>(pici);
                if (IS_INTRESOURCE(piciEx->lpVerbW))
                {
                    cmdOffset = LOWORD(reinterpret_cast<ULONG_PTR>(piciEx->lpVerbW));
                }
                else if (piciEx->lpVerbW)
                {
                    if (_wcsicmp(piciEx->lpVerbW, kVerbPlayW) == 0) cmdOffset = kCmdPlay;
                    else if (_wcsicmp(piciEx->lpVerbW, kVerbEnqueueW) == 0) cmdOffset = kCmdEnqueue;
                }
            }
            else
            {
                if (IS_INTRESOURCE(pici->lpVerb))
                {
                    cmdOffset = LOWORD(reinterpret_cast<ULONG_PTR>(pici->lpVerb));
                }
                else if (pici->lpVerb)
                {
                    if (_stricmp(pici->lpVerb, kVerbPlayA) == 0) cmdOffset = kCmdPlay;
                    else if (_stricmp(pici->lpVerb, kVerbEnqueueA) == 0) cmdOffset = kCmdEnqueue;
                }
            }

            if (cmdOffset != kCmdPlay && cmdOffset != kCmdEnqueue)
                return E_INVALIDARG;

            const char* action = (cmdOffset == kCmdPlay) ? "play" : "enqueue";
            const std::string payloadUtf8 = BuildCommandEnvelopeJsonUtf8(action, m_paths);
            const std::wstring pipeName = ReadHkcuStringValue(kRegConfigSubKey, L"PipeName");
            const std::wstring fullPipePath = pipeName.empty() ? std::wstring() : (L"\\\\.\\pipe\\" + pipeName);

            // Fast path: running instance accepts full batch directly over Named Pipe with zero process spawn
            if (!fullPipePath.empty() && TryWriteToPipeOnce(fullPipePath, payloadUtf8, 1200))
                return S_OK;

            // Cold start path: launch MyCoolPlayer.exe and deliver the same JSON envelope over Named Pipe once ready
            const std::wstring exePath = ResolveAppExePath();
            if (exePath.empty() || !LaunchAppProcess(exePath))
                return E_FAIL;

            if (fullPipePath.empty())
                return S_OK;

            HMODULE hSelf = nullptr;
            if (!GetModuleHandleExW(
                    GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                    reinterpret_cast<LPCWSTR>(&ColdStartPipeWorkerProc),
                    &hSelf))
            {
                return E_FAIL;
            }

            auto* job = new (std::nothrow) ColdStartDeliveryJob{ hSelf, fullPipePath, payloadUtf8 };
            if (!job)
            {
                FreeLibrary(hSelf);
                return E_OUTOFMEMORY;
            }

            g_dllRefCount.fetch_add(1, std::memory_order_relaxed);
            HANDLE hThread = CreateThread(nullptr, 0, &ColdStartPipeWorkerProc, job, 0, nullptr);
            if (!hThread)
            {
                g_dllRefCount.fetch_sub(1, std::memory_order_acq_rel);
                delete job;
                FreeLibrary(hSelf);
                return HRESULT_FROM_WIN32(GetLastError());
            }

            CloseHandle(hThread);
            return S_OK;
        }

        IFACEMETHODIMP GetCommandString(UINT_PTR idCmd, UINT uType, UINT*, CHAR* pszName, UINT cchMax) override
        {
            if (!pszName || cchMax == 0) return E_INVALIDARG;
            if (idCmd >= kCmdCount) return E_INVALIDARG;

            switch (uType)
            {
                case GCS_VERBA:
                    lstrcpynA(pszName, idCmd == kCmdPlay ? kVerbPlayA : kVerbEnqueueA, static_cast<int>(cchMax));
                    return S_OK;
                case GCS_VERBW:
                    lstrcpynW(reinterpret_cast<LPWSTR>(pszName), idCmd == kCmdPlay ? kVerbPlayW : kVerbEnqueueW, static_cast<int>(cchMax));
                    return S_OK;
                case GCS_HELPTEXTA:
                    lstrcpynA(pszName, idCmd == kCmdPlay ? "Play selected media with MyCoolPlayer" : "Enqueue selected media in MyCoolPlayer", static_cast<int>(cchMax));
                    return S_OK;
                case GCS_HELPTEXTW:
                    lstrcpynW(reinterpret_cast<LPWSTR>(pszName), idCmd == kCmdPlay ? kMenuTextPlay : kMenuTextEnqueue, static_cast<int>(cchMax));
                    return S_OK;
                case GCS_VALIDATEA:
                case GCS_VALIDATEW:
                    return S_OK;
                default:
                    return E_NOTIMPL;
            }
        }

    private:
        std::atomic<LONG> m_refCount{ 1 };
        std::vector<std::wstring> m_paths;
        HBITMAP m_hMenuBitmap = nullptr;
    };

    class ClassFactory final : public IClassFactory
    {
    public:
        ClassFactory()
        {
            g_dllRefCount.fetch_add(1, std::memory_order_relaxed);
        }

        ~ClassFactory()
        {
            g_dllRefCount.fetch_sub(1, std::memory_order_acq_rel);
        }

        IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
        {
            if (!ppv) return E_POINTER;
            *ppv = nullptr;
            if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory))
            {
                *ppv = static_cast<IClassFactory*>(this);
                AddRef();
                return S_OK;
            }
            return E_NOINTERFACE;
        }

        IFACEMETHODIMP_(ULONG) AddRef() override
        {
            return static_cast<ULONG>(m_refCount.fetch_add(1, std::memory_order_relaxed) + 1);
        }

        IFACEMETHODIMP_(ULONG) Release() override
        {
            const LONG next = m_refCount.fetch_sub(1, std::memory_order_acq_rel) - 1;
            if (next == 0)
                delete this;
            return static_cast<ULONG>(next);
        }

        IFACEMETHODIMP CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv) override
        {
            if (!ppv) return E_POINTER;
            *ppv = nullptr;
            if (pUnkOuter) return CLASS_E_NOAGGREGATION;

            auto* handler = new (std::nothrow) ContextMenuHandler();
            if (!handler) return E_OUTOFMEMORY;

            HRESULT hr = handler->QueryInterface(riid, ppv);
            handler->Release();
            return hr;
        }

        IFACEMETHODIMP LockServer(BOOL fLock) override
        {
            if (fLock) g_dllRefCount.fetch_add(1, std::memory_order_relaxed);
            else g_dllRefCount.fetch_sub(1, std::memory_order_acq_rel);
            return S_OK;
        }

    private:
        std::atomic<LONG> m_refCount{ 1 };
    };
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ulReason, LPVOID)
{
    if (ulReason == DLL_PROCESS_ATTACH)
    {
        g_hInstance = hModule;
        DisableThreadLibraryCalls(hModule);
    }
    return TRUE;
}

STDAPI DllCanUnloadNow()
{
    return g_dllRefCount.load(std::memory_order_acquire) == 0 ? S_OK : S_FALSE;
}

STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (!IsEqualCLSID(rclsid, CLSID_MyCoolPlayerShellExt))
        return CLASS_E_CLASSNOTAVAILABLE;

    auto* factory = new (std::nothrow) ClassFactory();
    if (!factory) return E_OUTOFMEMORY;

    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}
