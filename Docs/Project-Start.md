# Starting a product from this template

1. Establish the product and requested target from the conversation. Ask only for genuinely missing product/target information.
2. Create the project with dotnet new MyMauiBlazorWebTemplate using its actual name and output path. For an existing derived project, continue in place.
3. Read AGENTS.md and Architecture.md before writing product UI.
4. Choose optional modules immediately: account/profile code and Firebase belong only in products that need them. Remove unused modules from the generated project, including package/configuration references. Keep the original template as the recovery source.
5. Map requested features to existing controls, services and C# design centers. State that mapping briefly. Reuse or extend the relevant contract; introduce a new component only for a distinct responsibility.
6. Adapt the palette, shared measures and shared style builders. Keep page-specific layout in paired Css.razor files and ensure they are rendered.
7. Preserve MainLayout theme/lifecycle wiring. Configure optional navigation centrally. Match generated navigation routes to real pages.
8. Narrow target-framework configuration in the generated product to its requested target when needed. Do not force Web or mobile development into a Windows task.
9. Run the limited architecture inspection after changes to its inspected connections, build the selected host and check affected behavior.
10. Supply the product's real README and project documentation. Keep these architecture instructions linked from its AGENTS file.

## Identity and initialization

Template source names are MyCoolPlayer and its MainProject namespace; dotnet new replaces them. Constants/AppConstants is the existing application identity center. Extend it rather than adding another class with the same responsibility.

The template provides a Logger, UI values, navigation and optional service scaffolds. When applying CSharpProgram or another coding skill, inspect these equivalents before copying its starter files. Add missing settings/localization/recovery capabilities in the existing structure without creating duplicate centers.

## Optional account/Firebase removal

For an application without accounts, inspect and remove AuthService, UserProfileService, UserProfileData, AuthGatePromptHost and account-only constants/usings. Retain general controls and layout.

For an application without Firebase, remove Plugin.Firebase from MainProject.csproj and the unused Firebase files under PlatformResources. The host's real Android/iOS manifests and resources are separate and should not be discarded as Firebase cleanup.

For an account application, inspect the scaffolds and bind real authentication/storage into their existing responsibilities. Empty Task.CompletedTask methods and example memory values are not completed persistence.

## Restoring a needed module

The original source is the installed `MyMauiBlazorWebTemplate` template package. Copy only the relevant module, adapt MyCoolPlayer namespaces and actual platform settings, and merge into the current application. Never recreate the whole product to recover one module.

## Selected-target publishing

Run from the generated project root:

    pwsh -File Publish.ps1 -Target Windows
    pwsh -File Publish.ps1 -Target Windows -RuntimeIdentifier win-arm64
    pwsh -File Publish.ps1 -Target Web
    pwsh -File Publish.ps1 -Target Android

Choose one command for the requested target. The helper builds output; product signing, portable deployment, release approval and packaging follow the user's instructions and applicable delivery skill. Other target output directories are preserved.
