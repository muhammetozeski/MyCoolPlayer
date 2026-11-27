using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;
namespace MyCoolPlayer.MainProject.UI.Elements.Core;

/// <summary>Gives controls with one designated native element shared geometry, positioning, focus, and scrolling APIs.</summary>
public class CoreElement:ThemeComponent,IAsyncDisposable
{
    [Inject] protected IJSRuntime ElementJavaScript {get;set;}=default!;
    protected ElementReference NativeElement;
    [CascadingParameter] protected CoreTooltip? ParentTooltip {get;set;}
    [CascadingParameter] protected ControlDescription? FieldDescription {get;set;}
    protected readonly string DescriptionId="tip-"+Guid.NewGuid().ToString("N");
    protected string Description(IReadOnlyDictionary<string,object>? attributes)
    {
        if(attributes?.TryGetValue("data-tooltip",out var explicitHelp)==true)return explicitHelp?.ToString()??"";
        if(FieldDescription is not null)return FieldDescription.Text;
        if(attributes?.TryGetValue("title",out var titleText)==true && !string.IsNullOrWhiteSpace(titleText?.ToString()))return titleText.ToString()!;
        return "";
    }
    protected bool NeedsTooltip(IReadOnlyDictionary<string,object>? attributes)=>Description(attributes).Length>0;
    protected IReadOnlyDictionary<string,object>? HtmlAttributes(IReadOnlyDictionary<string,object>? attributes,bool stripStyle=false)
    {
        if(attributes is null)return null;
        var result=new Dictionary<string,object>(attributes);
        result.Remove("title");
        if(stripStyle)result.Remove("style");
        if(NeedsTooltip(attributes))result["aria-describedby"]=DescriptionId;
        else if(ParentTooltip is not null)result["aria-describedby"]=ParentTooltip.Id;
        return result;
    }
    protected string? NativeStyle(IReadOnlyDictionary<string,object>? attributes)=>WithPosition(attributes?.TryGetValue("style",out var style)==true?style?.ToString():null);
    ElementHandle? Handle;
    string PositionStyle="";
    public ElementHandle DomElement=>Handle??=new(ElementJavaScript,()=>NativeElement);
    public ValueTask<ElementBounds> GetBoundsAsync(CancellationToken token=default)=>DomElement.GetBoundsAsync(token);
    /// <summary>Reads viewport bounds safely and returns null if the element is detached or the JS bridge is disconnecting.</summary>
    /// <param name="token">Optional cancellation token.</param>
    public async ValueTask<ElementBounds?> TryGetBoundsAsync(CancellationToken token=default)
    {
        try{return await DomElement.GetBoundsAsync(token);}
        catch(Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException or JSException){return null;}
    }
    public async Task SetPositionAsync(double x,double y,ElementPositionMode mode=ElementPositionMode.Fixed,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if(!double.IsFinite(x)||!double.IsFinite(y))throw new ArgumentOutOfRangeException(nameof(x));
        PositionStyle=string.Create(CultureInfo.InvariantCulture,$"position:{(mode==ElementPositionMode.Fixed?"fixed":"absolute")};left:{x}px;top:{y}px;");
        await InvokeAsync(StateHasChanged);
        await DomElement.SetPositionAsync(x,y,mode,token);
    }
    protected string? WithPosition(string? style)
    {
        bool hasStyle=!string.IsNullOrWhiteSpace(style);
        bool hasPos=!string.IsNullOrWhiteSpace(PositionStyle);
        if(!hasStyle&&!hasPos)return null;
        if(!hasStyle)return PositionStyle;
        if(!hasPos)return style;
        return $"{style!.TrimEnd(';')};{PositionStyle}";
    }
    public ValueTask FocusAsync(bool preventScroll=true)=>NativeElement.FocusAsync(preventScroll);
    /// <summary>Focuses the bound native element and selects its text content when supported.</summary>
    /// <param name="token">Optional cancellation token.</param>
    public ValueTask FocusAndSelectAsync(CancellationToken token=default)=>DomElement.FocusAndSelectAsync(token);
    /// <summary>Smoothly scrolls the bound native element so <paramref name="targetY"/> sits near the upper-middle of its viewport.</summary>
    /// <param name="targetY">Vertical content offset in CSS pixels computed on the C# side.</param>
    /// <param name="token">Optional cancellation token.</param>
    public ValueTask ScrollToCenterAsync(double targetY,CancellationToken token=default)=>DomElement.ScrollToCenterAsync(targetY,token);
    public virtual async ValueTask DisposeAsync(){if(Handle is not null)await Handle.DisposeAsync();}
}
