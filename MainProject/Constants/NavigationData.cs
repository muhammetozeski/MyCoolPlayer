/// <summary>
/// Holds active navigation pages for the NavigationGenerator source generator.
/// Keep this strictly synchronized with actual @page Razor pages in MainProject/UI/Pages.
/// </summary>
static class NavigationData
{
    static (string Name, string Icon)[] Pages => [("Home", "⌂")];
}
