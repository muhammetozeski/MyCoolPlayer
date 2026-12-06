#if WINDOWS
using System.Runtime.InteropServices;
using MyCoolPlayer.MainProject.Constants;
using MyCoolPlayer.MainProject.Services.Platform;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace MyCoolPlayer.Platforms.Windows;

/// <summary>
/// Captures the WinUI 3 HWND on the GPU via <see cref="Direct3D11CaptureFramePool"/>, reads only the single 4-byte (1x1) pixel
/// beneath the cursor using ping-pong <c>D3D11_MAP_FLAG_DO_NOT_WAIT</c> staging textures, and toggles <c>WS_EX_TRANSPARENT</c>
/// against a <see cref="byte"/> <see cref="MinimumClickableAlpha"/> threshold while preserving Explorer drag-and-drop.
/// </summary>
internal sealed unsafe class PixelHitTestEngine : IDisposable
{
    const bool IsLogEnabled = true;

    const int GwlExStyle = -20;
    const uint WsExTransparent = 0x00000020;
    const uint WsExLayered = 0x00080000;
    const int VkLButton = 0x01;
    const int VkRButton = 0x02;
    const int VkMButton = 0x04;
    const uint D3D11MapRead = 1;
    const uint D3D11MapFlagDoNotWait = 0x100000;
    const int D3DDriverTypeHardware = 1;
    const int D3DDriverTypeWarp = 5;
    const int DxgiErrorWasStillDrawing = unchecked((int)0x887A000A);
    const int DxgiErrorInvalidCall = unchecked((int)0x887A0001);
    const int DxgiErrorDeviceRemoved = unchecked((int)0x887A0005);
    const int DxgiErrorDeviceHung = unchecked((int)0x887A0006);
    const int DxgiErrorDeviceReset = unchecked((int)0x887A0007);
    const int DxgiErrorDriverInternalError = unchecked((int)0x887A0020);
    const int RoEClosed = unchecked((int)0x80000013);
    const long MinGpuRecoveryIntervalMs = 500;
    const long FailedGpuRecoveryBackoffMs = 1500;

    readonly IntPtr _hwnd;
    int _winLeft;
    int _winTop;

    IntPtr _d3dDevice;
    IntPtr _d3dContext;
    IDirect3DDevice? _winrtDevice;
    GraphicsCaptureItem? _captureItem;
    Direct3D11CaptureFramePool? _framePool;
    GraphicsCaptureSession? _captureSession;

    IntPtr _gpuCacheTex;
    readonly IntPtr[] _staging1x1 = new IntPtr[2];
    readonly bool[] _slotPending = new bool[2];
    int _writeSlot;
    bool _stagingPrimed;
    int _texW;
    int _texH;

    volatile byte _minimumClickableAlpha = AppConstants.DefaultMinimumClickableAlpha;
    volatile bool _interactionLocked;
    volatile bool _suspended;
    volatile bool _wgcRunning;
    bool _isClickThrough;
    bool _wasAnyMouseButtonDown;
    bool _mouseDownStartedInsideWindow;
    bool _d3dHealthy;
    bool _disposed;
    long _nextRecoveryAllowedTick64;

    int _lastCursorX;
    int _lastCursorY;
    byte _lastAlpha;

    /// <summary>Invoked on the worker loop when physical left-mouse release ends an active interaction lock.</summary>
    public Action? OnInteractionEnded;

    /// <summary>Gets or sets the minimum pixel alpha (<see cref="byte"/>: 0..255) that captures mouse input.</summary>
    public byte MinimumClickableAlpha
    {
        get => _minimumClickableAlpha;
        set
        {
            byte prev = _minimumClickableAlpha;
            _minimumClickableAlpha = value;
            if (prev != value)
                Log($"MinimumClickableAlpha changed: {prev} -> {value}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Initializes the D3D11 device and 1x1 ping-pong staging textures for the target WinUI 3 stage window.</summary>
    /// <param name="hwnd">Target top-level Win32 window handle.</param>
    /// <param name="winLeft">Physical screen X origin of the stage window.</param>
    /// <param name="winTop">Physical screen Y origin of the stage window.</param>
    /// <param name="initialMinimumAlpha">Initial <see cref="byte"/> alpha clickability threshold.</param>
    public PixelHitTestEngine(IntPtr hwnd, int winLeft, int winTop, byte initialMinimumAlpha)
    {
        _hwnd = hwnd;
        _winLeft = winLeft;
        _winTop = winTop;
        _minimumClickableAlpha = initialMinimumAlpha;
        InitD3D();
    }

    /// <summary>Updates the physical screen origin when the stage work area changes.</summary>
    /// <param name="winLeft">New physical left coordinate.</param>
    /// <param name="winTop">New physical top coordinate.</param>
    public void UpdateOrigin(int winLeft, int winTop)
    {
        _winLeft = winLeft;
        _winTop = winTop;
    }

    /// <summary>True when the stage is disposed, hidden to tray, or minimized to taskbar so GPU capture can sleep.</summary>
    public bool IsDormant => _disposed || _suspended || (_hwnd != IntPtr.Zero && IsIconic(_hwnd));

    /// <summary>Suspends or resumes GPU hit-testing (for example while hidden to the system tray).</summary>
    /// <param name="suspended">True to pause GPU reads; false to resume.</param>
    public void SetSuspended(bool suspended)
    {
        _suspended = suspended;
        if (suspended && _wgcRunning)
            ReleaseCaptureObjectsOnly();
    }

    /// <summary>Locks <c>WS_EX_TRANSPARENT</c> off during an active pointer-captured window drag, resize, or item drag.</summary>
    /// <param name="locked">True when interaction starts; false when finished.</param>
    public void SetInteractionLock(bool locked)
    {
        _interactionLocked = locked;
        if (locked)
            SetClickThrough(false);
    }

    /// <summary>Returns a thread-safe snapshot of cursor position, GPU alpha, threshold, and click-through state.</summary>
    /// <returns>Current <see cref="StageAlphaSnapshot"/>.</returns>
    public StageAlphaSnapshot GetSnapshot() =>
        new(_lastCursorX, _lastCursorY, _lastAlpha, _minimumClickableAlpha, _isClickThrough);

    /// <summary>Executes one 100 Hz iteration: GPU VRAM frame refresh, 4-byte alpha read, and <c>WS_EX_TRANSPARENT</c> toggle.</summary>
    public void Tick()
    {
        if (_disposed) return;
        if (_suspended || IsIconic(_hwnd))
        {
            if (_wgcRunning)
                ReleaseCaptureObjectsOnly();
            return;
        }

        bool hasCursor = GetCursorPos(out POINT pt);
        int lx = hasCursor ? pt.X - _winLeft : -1;
        int ly = hasCursor ? pt.Y - _winTop : -1;

        bool anyButtonDown = IsAnyMouseButtonDown();
        if (anyButtonDown && !_wasAnyMouseButtonDown)
            _mouseDownStartedInsideWindow = !_isClickThrough;
        else if (!anyButtonDown)
            _mouseDownStartedInsideWindow = false;
        _wasAnyMouseButtonDown = anyButtonDown;

        if (_interactionLocked)
        {
            if (!IsLeftMouseDown())
            {
                _interactionLocked = false;
                OnInteractionEnded?.Invoke();
            }
            else
            {
                SetClickThrough(false);
            }
        }

        if (!_d3dHealthy || _d3dDevice == IntPtr.Zero || _d3dContext == IntPtr.Zero)
        {
            ForceClickableFailSafe();
            if (Environment.TickCount64 >= _nextRecoveryAllowedTick64)
                RecoverGpuPipeline("TickUnhealthyDevice", DxgiErrorDeviceRemoved, null);
            return;
        }

        int removedReason = DeviceGetDeviceRemovedReason(_d3dDevice);
        if (removedReason != 0)
        {
            ForceClickableFailSafe();
            RecoverGpuPipeline("GetDeviceRemovedReason", removedReason, null);
            return;
        }

        if (!_wgcRunning)
            EnsureCaptureStarted();

        bool gotNewFrame = DrainLatestGpuFrame();
        if (!_d3dHealthy || _d3dContext == IntPtr.Zero)
        {
            ForceClickableFailSafe();
            return;
        }

        if (!hasCursor) return;
        bool cursorMoved = lx != _lastCursorX || ly != _lastCursorY;
        _lastCursorX = lx;
        _lastCursorY = ly;

        if (lx >= 0 && ly >= 0 && lx < _texW && ly < _texH && _gpuCacheTex != IntPtr.Zero)
        {
            bool needCopy = cursorMoved || gotNewFrame || !_stagingPrimed;
            bool hasPendingRead = _slotPending[0] || _slotPending[1];
            if (needCopy || hasPendingRead)
            {
                try
                {
                    int readSlot = 1 - _writeSlot;
                    if (needCopy)
                    {
                        D3D11_BOX box = new()
                        {
                            Left = (uint)lx,
                            Top = (uint)ly,
                            Front = 0,
                            Right = (uint)(lx + 1),
                            Bottom = (uint)(ly + 1),
                            Back = 1
                        };
                        ContextCopySubresourceRegion(_d3dContext, _staging1x1[_writeSlot], 0, 0, 0, 0, _gpuCacheTex, 0, in box);
                        _slotPending[_writeSlot] = true;
                        _stagingPrimed = true;
                        _writeSlot = readSlot;
                        readSlot = _writeSlot;
                    }
                    else
                    {
                        readSlot = _slotPending[1 - _writeSlot] ? (1 - _writeSlot) : _writeSlot;
                    }

                    if (_slotPending[readSlot])
                    {
                        int hr = ContextMap(_d3dContext, _staging1x1[readSlot], 0, D3D11MapRead, D3D11MapFlagDoNotWait, out D3D11_MAPPED_SUBRESOURCE mapped);
                        if (hr == 0 && mapped.pData != IntPtr.Zero)
                        {
                            try
                            {
                                _lastAlpha = ((byte*)mapped.pData)[3];
                                _slotPending[readSlot] = false;
                            }
                            finally
                            {
                                ContextUnmap(_d3dContext, _staging1x1[readSlot], 0);
                            }
                        }
                        else if (hr < 0 && hr != DxgiErrorWasStillDrawing)
                        {
                            ForceClickableFailSafe();
                            RecoverGpuPipeline("ContextMap", hr, null);
                            return;
                        }
                    }
                }
                catch (Exception gpuReadEx)
                {
                    ForceClickableFailSafe();
                    int hr = gpuReadEx is COMException comEx ? comEx.HResult : DxgiErrorDeviceRemoved;
                    RecoverGpuPipeline("StagingCopyOrMap", hr, gpuReadEx);
                    return;
                }
            }
        }
        else
        {
            _lastAlpha = 0;
        }

        // Freeze click-through only when mouse-down originated inside an opaque panel; Explorer file drags from outside enter seamlessly.
        if (!_interactionLocked && !_mouseDownStartedInsideWindow)
        {
            bool shouldPassThrough = _lastAlpha < _minimumClickableAlpha;
            if (shouldPassThrough != _isClickThrough)
                SetClickThrough(shouldPassThrough);
        }
    }

    bool DrainLatestGpuFrame()
    {
        if (_framePool is null) return false;
        Direct3D11CaptureFrame? latest = null;
        try
        {
            while (true)
            {
                Direct3D11CaptureFrame? next = _framePool.TryGetNextFrame();
                if (next is null) break;
                latest?.Dispose();
                latest = next;
            }
            if (latest is null) return false;

            SizeInt32 sz = latest.ContentSize;
            if (sz.Width > 0 && sz.Height > 0 && (sz.Width != _texW || sz.Height != _texH))
            {
                _framePool.Recreate(_winrtDevice!, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, sz);
                RecreateGpuCacheTexture(sz.Width, sz.Height);
            }

            if (_gpuCacheTex == IntPtr.Zero) return false;
            IntPtr srcTex = GetD3D11TextureFromSurface(latest.Surface);
            try
            {
                ContextCopyResource(_d3dContext, _gpuCacheTex, srcTex);
                return true;
            }
            finally
            {
                if (srcTex != IntPtr.Zero) Marshal.Release(srcTex);
            }
        }
        catch (Exception ex)
        {
            ForceClickableFailSafe();
            int hr = ex is COMException comEx ? comEx.HResult : RoEClosed;
            LogSafely($"WGC frame drain faulted (hr=0x{hr:X8}); unlocking clickability and recovering GPU capture: {ex.Message}", isRun: IsLogEnabled);
            RecoverGpuPipeline("DrainLatestGpuFrame", hr, ex);
            return false;
        }
        finally
        {
            latest?.Dispose();
        }
    }

    void InitD3D()
    {
        try
        {
            InitD3DWithDriverType(D3DDriverTypeHardware);
            _d3dHealthy = true;
        }
        catch (Exception hwEx)
        {
            ForceClickableFailSafe();
            LogSafely($"D3D11 Hardware device init failed; attempting WARP software rasterizer fallback: {hwEx}", isRun: IsLogEnabled);
            ReleaseAllGpuResources();
            try
            {
                InitD3DWithDriverType(D3DDriverTypeWarp);
                _d3dHealthy = true;
                LogSafely("D3D11 WARP software device fallback succeeded.", isRun: IsLogEnabled);
            }
            catch (Exception warpEx)
            {
                ReleaseAllGpuResources();
                _d3dHealthy = false;
                _nextRecoveryAllowedTick64 = Environment.TickCount64 + FailedGpuRecoveryBackoffMs;
                ForceClickableFailSafe();
                LogSafely($"D3D11 Hardware + WARP init both failed; window forced clickable in fail-safe mode: {new AggregateException(hwEx, warpEx)}", isRun: IsLogEnabled);
            }
        }
    }

    void InitD3DWithDriverType(int driverType)
    {
        const uint bgraSupportFlag = 0x20;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(
            IntPtr.Zero, driverType, IntPtr.Zero, bgraSupportFlag, IntPtr.Zero, 0, 7,
            out _d3dDevice, out int featureLevel, out _d3dContext));

        D3D11_TEXTURE2D_DESC desc1x1 = new()
        {
            Width = 1, Height = 1, MipLevels = 1, ArraySize = 1,
            Format = 87, SampleDescCount = 1, SampleDescQuality = 0,
            Usage = 3, BindFlags = 0, CPUAccessFlags = 0x20000, MiscFlags = 0
        };
        Marshal.ThrowExceptionForHR(DeviceCreateTexture2D(_d3dDevice, in desc1x1, IntPtr.Zero, out _staging1x1[0]));
        Marshal.ThrowExceptionForHR(DeviceCreateTexture2D(_d3dDevice, in desc1x1, IntPtr.Zero, out _staging1x1[1]));

        Guid dxgiDevGuid = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(_d3dDevice, in dxgiDevGuid, out IntPtr dxgiDev));
        try
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgiDev, out IntPtr inspectable));
            try { _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
            finally { Marshal.Release(inspectable); }
        }
        finally { Marshal.Release(dxgiDev); }

        string modeLabel = driverType == D3DDriverTypeWarp ? "WARP" : "Hardware";
        Log($"PixelHitTestEngine D3D11 ({modeLabel}) initialized; featureLevel=0x{featureLevel:X}; minAlpha={_minimumClickableAlpha}", isRun: IsLogEnabled);
    }

    void RecoverGpuPipeline(string trigger, int hresult, Exception? triggerEx)
    {
        ForceClickableFailSafe();
        if (_disposed) return;

        long now = Environment.TickCount64;
        if (now < _nextRecoveryAllowedTick64) return;
        _nextRecoveryAllowedTick64 = now + MinGpuRecoveryIntervalMs;

        int devReason = _d3dDevice != IntPtr.Zero ? DeviceGetDeviceRemovedReason(_d3dDevice) : DxgiErrorDeviceRemoved;
        bool deviceLost = IsDeviceLostHResult(hresult) || devReason != 0 || _d3dDevice == IntPtr.Zero || _winrtDevice is null;

        LogSafely(
            $"GPU hit-test recovery triggered by {trigger} (hr=0x{hresult:X8}, deviceRemovedReason=0x{devReason:X8}, deviceLost={deviceLost}); error={triggerEx?.Message ?? "n/a"}",
            isRun: IsLogEnabled);

        try
        {
            if (deviceLost)
                throw new COMException("D3D11 device requires full recreation.", devReason != 0 ? devReason : hresult);

            ReleaseCaptureObjectsOnly();
            EnsureCaptureStarted();
            if (!_wgcRunning)
                throw new InvalidOperationException("WGC capture session did not restart on existing D3D11 device.");

            _d3dHealthy = true;
            LogSafely($"GPU hit-test Tier 1 recovery succeeded (rebuilt WGC frame pool on existing D3D11 device).", isRun: IsLogEnabled);
        }
        catch (Exception tier1Ex)
        {
            LogSafely($"GPU hit-test Tier 1 recovery escalated to full Hardware D3D11 rebuild: {tier1Ex.Message}", isRun: IsLogEnabled);
            try
            {
                ReleaseAllGpuResources();
                InitD3DWithDriverType(D3DDriverTypeHardware);
                _d3dHealthy = true;
                EnsureCaptureStarted();
                LogSafely("GPU hit-test Tier 2 recovery succeeded (recreated Hardware D3D11 device, staging textures, and WGC pool).", isRun: IsLogEnabled);
            }
            catch (Exception tier2Ex)
            {
                LogSafely($"GPU hit-test Tier 2 (Hardware D3D11) failed; attempting Tier 3 WARP D3D11 recreation: {tier2Ex.Message}", isRun: IsLogEnabled);
                try
                {
                    ReleaseAllGpuResources();
                    InitD3DWithDriverType(D3DDriverTypeWarp);
                    _d3dHealthy = true;
                    EnsureCaptureStarted();
                    LogSafely("GPU hit-test Tier 3 recovery succeeded via WARP software D3D11 device.", isRun: IsLogEnabled);
                }
                catch (Exception tier3Ex)
                {
                    ReleaseAllGpuResources();
                    _d3dHealthy = false;
                    _nextRecoveryAllowedTick64 = Environment.TickCount64 + FailedGpuRecoveryBackoffMs;
                    ForceClickableFailSafe();
                    LogSafely(
                        $"All 3 GPU hit-test recovery tiers failed; window remains clickable in fail-safe mode: {new AggregateException(tier1Ex, tier2Ex, tier3Ex)}",
                        isRun: IsLogEnabled);
                }
            }
        }
    }

    static bool IsDeviceLostHResult(int hr) =>
        hr is DxgiErrorDeviceRemoved
            or DxgiErrorDeviceHung
            or DxgiErrorDeviceReset
            or DxgiErrorDriverInternalError
            or DxgiErrorInvalidCall;

    void ForceClickableFailSafe()
    {
        _lastAlpha = 255;
        try
        {
            SetClickThrough(false);
        }
        catch (Exception ex)
        {
            LogSafely($"ForceClickableFailSafe SetClickThrough(false) error: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    void ReleaseCaptureObjectsOnly()
    {
        _wgcRunning = false;
        _stagingPrimed = false;
        _slotPending[0] = false;
        _slotPending[1] = false;
        _texW = 0;
        _texH = 0;

        try { _captureSession?.Dispose(); } catch { }
        _captureSession = null;
        try { _framePool?.Dispose(); } catch { }
        _framePool = null;
        _captureItem = null;

        if (_gpuCacheTex != IntPtr.Zero)
        {
            Marshal.Release(_gpuCacheTex);
            _gpuCacheTex = IntPtr.Zero;
        }
    }

    void ReleaseAllGpuResources()
    {
        ReleaseCaptureObjectsOnly();
        _winrtDevice = null;
        for (int i = 0; i < _staging1x1.Length; i++)
        {
            if (_staging1x1[i] != IntPtr.Zero)
            {
                Marshal.Release(_staging1x1[i]);
                _staging1x1[i] = IntPtr.Zero;
            }
        }
        if (_d3dContext != IntPtr.Zero)
        {
            Marshal.Release(_d3dContext);
            _d3dContext = IntPtr.Zero;
        }
        if (_d3dDevice != IntPtr.Zero)
        {
            Marshal.Release(_d3dDevice);
            _d3dDevice = IntPtr.Zero;
        }
    }

    void EnsureCaptureStarted()
    {
        if (_wgcRunning || _disposed || _winrtDevice is null) return;
        try
        {
            _captureItem = CreateCaptureItemForWindow(_hwnd);
            if (_captureItem is null)
            {
                ForceClickableFailSafe();
                return;
            }

            SizeInt32 size = _captureItem.Size;
            if (size.Width <= 0 || size.Height <= 0)
            {
                ForceClickableFailSafe();
                return;
            }

            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                _winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            _captureSession = _framePool.CreateCaptureSession(_captureItem);
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                try { _captureSession.IsCursorCaptureEnabled = false; } catch { }
            }
            _ = TryDisableCaptureBorder(_captureSession);
            _captureSession.StartCapture();
            _wgcRunning = true;
            Log($"WGC 4-byte capture started; size={size.Width}x{size.Height}", isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            ForceClickableFailSafe();
            ReleaseCaptureObjectsOnly();
            int hr = ex is COMException comEx ? comEx.HResult : 0;
            LogSafely($"EnsureCaptureStarted error (hr=0x{hr:X8}): {ex.Message}", isRun: IsLogEnabled);
            if (IsDeviceLostHResult(hr))
                RecoverGpuPipeline("EnsureCaptureStarted", hr, ex);
        }
    }

    void RecreateGpuCacheTexture(int w, int h)
    {
        if (_gpuCacheTex != IntPtr.Zero)
        {
            Marshal.Release(_gpuCacheTex);
            _gpuCacheTex = IntPtr.Zero;
        }
        _texW = w;
        _texH = h;
        _stagingPrimed = false;
        _slotPending[0] = false;
        _slotPending[1] = false;

        D3D11_TEXTURE2D_DESC gpuDesc = new()
        {
            Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1,
            Format = 87, SampleDescCount = 1, SampleDescQuality = 0,
            Usage = 0, BindFlags = 0, CPUAccessFlags = 0, MiscFlags = 0
        };
        Marshal.ThrowExceptionForHR(DeviceCreateTexture2D(_d3dDevice, in gpuDesc, IntPtr.Zero, out _gpuCacheTex));
    }

    void SetClickThrough(bool enable)
    {
        nint ex = GetWindowLongPtr(_hwnd, GwlExStyle);
        nint next = enable
            ? (ex | (nint)WsExTransparent | (nint)WsExLayered)
            : (ex & ~((nint)WsExTransparent | (nint)WsExLayered));
        if (next != ex)
            SetWindowLongPtr(_hwnd, GwlExStyle, next);
        _isClickThrough = enable;
    }

    static bool IsLeftMouseDown() => (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
    static bool IsAnyMouseButtonDown() =>
        (GetAsyncKeyState(VkLButton) & 0x8000) != 0 ||
        (GetAsyncKeyState(VkRButton) & 0x8000) != 0 ||
        (GetAsyncKeyState(VkMButton) & 0x8000) != 0;

    static bool TryDisableCaptureBorder(GraphicsCaptureSession session)
    {
        try
        {
            IObjectReference objRef = ((IWinRTObject)session).NativeObject;
            Guid iidSession3 = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
            if (objRef.TryAs(iidSession3, out IntPtr pSes3) >= 0 && pSes3 != IntPtr.Zero)
            {
                try
                {
                    void** vtbl = *(void***)pSes3;
                    var putBorderRequired = (delegate* unmanaged[Stdcall]<IntPtr, byte, int>)vtbl[7];
                    return putBorderRequired(pSes3, 0) >= 0;
                }
                finally { Marshal.Release(pSes3); }
            }
        }
        catch { }
        return false;
    }

    static GraphicsCaptureItem? CreateCaptureItemForWindow(IntPtr hwnd)
    {
        var factory = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        Guid itemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        int hr = factory.CreateForWindow(hwnd, in itemIid, out IntPtr itemPtr);
        if (hr != 0 || itemPtr == IntPtr.Zero) return null;
        try { return MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPtr); }
        finally { Marshal.Release(itemPtr); }
    }

    static IntPtr GetD3D11TextureFromSurface(IDirect3DSurface surface)
    {
        var access = surface.As<IDirect3DDxgiInterfaceAccess>();
        Guid texIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        Marshal.ThrowExceptionForHR(access.GetInterface(in texIid, out IntPtr texPtr));
        return texPtr;
    }

    static int DeviceCreateTexture2D(IntPtr device, in D3D11_TEXTURE2D_DESC desc, IntPtr initData, out IntPtr tex)
    {
        void** vtbl = *(void***)device;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, in D3D11_TEXTURE2D_DESC, IntPtr, out IntPtr, int>)vtbl[5];
        return fn(device, in desc, initData, out tex);
    }

    static int DeviceGetDeviceRemovedReason(IntPtr device)
    {
        if (device == IntPtr.Zero) return DxgiErrorDeviceRemoved;
        void** vtbl = *(void***)device;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[39];
        return fn(device);
    }

    static void ContextCopySubresourceRegion(IntPtr ctx, IntPtr dst, uint dstSub, uint dstX, uint dstY, uint dstZ, IntPtr src, uint srcSub, in D3D11_BOX box)
    {
        void** vtbl = *(void***)ctx;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, in D3D11_BOX, void>)vtbl[46];
        fn(ctx, dst, dstSub, dstX, dstY, dstZ, src, srcSub, in box);
    }

    static void ContextCopyResource(IntPtr ctx, IntPtr dst, IntPtr src)
    {
        void** vtbl = *(void***)ctx;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)vtbl[47];
        fn(ctx, dst, src);
    }

    static int ContextMap(IntPtr ctx, IntPtr res, uint sub, uint mapType, uint mapFlags, out D3D11_MAPPED_SUBRESOURCE mapped)
    {
        void** vtbl = *(void***)ctx;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, out D3D11_MAPPED_SUBRESOURCE, int>)vtbl[14];
        return fn(ctx, res, sub, mapType, mapFlags, out mapped);
    }

    static void ContextUnmap(IntPtr ctx, IntPtr res, uint sub)
    {
        void** vtbl = *(void***)ctx;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)vtbl[15];
        fn(ctx, res, sub);
    }

    /// <summary>Stops GPU capture and releases all native D3D11 textures and devices.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _d3dHealthy = false;
        ForceClickableFailSafe();
        ReleaseAllGpuResources();
    }

    #region Native COM & Win32 Interop
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        [PreserveSig]
        int CreateForWindow(IntPtr window, in Guid iid, out IntPtr result);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDirect3DDxgiInterfaceAccess
    {
        [PreserveSig]
        int GetInterface(in Guid iid, out IntPtr p);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct D3D11_TEXTURE2D_DESC
    {
        public uint Width, Height, MipLevels, ArraySize, Format;
        public uint SampleDescCount, SampleDescQuality;
        public uint Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct D3D11_BOX { public uint Left, Top, Front, Right, Bottom, Back; }

    [StructLayout(LayoutKind.Sequential)]
    struct D3D11_MAPPED_SUBRESOURCE { public IntPtr pData; public uint RowPitch; public uint DepthPitch; }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr pAdapter, int driverType, IntPtr software, uint flags, IntPtr featureLevels, uint featureLevelCount, uint sdkVersion, out IntPtr ppDevice, out int pFeatureLevel, out IntPtr ppImmediateContext);

    [DllImport("d3d11.dll")]
    static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern nint GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern nint SetWindowLongPtr(IntPtr hWnd, int nIndex, nint dwNewLong);
    #endregion
}
#endif
