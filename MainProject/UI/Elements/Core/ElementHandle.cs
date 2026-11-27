using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
namespace MyCoolPlayer.MainProject.UI.Elements.Core;

/// <summary>A viewport-relative geometry snapshot; browser layout cost is separate from reference lookup.</summary>
public sealed record ElementBounds(double X,double Y,double Width,double Height,double ViewportWidth,double ViewportHeight)
{
    public double Right=>X+Width;
    public double Bottom=>Y+Height;
    public bool Contains(double x,double y)=>x>=X&&x<=Right&&y>=Y&&y<=Bottom;
}
public enum ElementPositionMode { Absolute, Fixed }
/// <summary>A viewport-relative point, usable by cursor tooltips and context menus.</summary>
public sealed record PopupPoint(double X,double Y);

/// <summary>Retains a direct browser-object handle after binding, without repeated selector searches in application code.</summary>
public sealed class ElementHandle(IJSRuntime javascript,Func<ElementReference> currentElement):IAsyncDisposable
{
    const bool IsLogEnabled=false;
    readonly SemaphoreSlim Gate=new(1,1);
    IJSObjectReference? Module,Handle;
    ElementReference Bound;
    bool Disposed;
    public async ValueTask<ElementBounds> GetBoundsAsync(CancellationToken token=default)
    {
        await Gate.WaitAsync(token);
        try{var bounds=await (await BindAsync(token)).InvokeAsync<ElementBounds>("bounds",token).AsTask().WaitAsync(token);Log($"Native bounds read; bounds={bounds}",Run:IsLogEnabled);return bounds;}
        finally{Gate.Release();}
    }
    public async ValueTask SetPositionAsync(double x,double y,ElementPositionMode mode=ElementPositionMode.Fixed,CancellationToken token=default)
    {
        if(!double.IsFinite(x)||!double.IsFinite(y))throw new ArgumentOutOfRangeException(nameof(x));
        await Gate.WaitAsync(token);
        try{await (await BindAsync(token)).InvokeVoidAsync("position",token,x,y,mode==ElementPositionMode.Fixed?"fixed":"absolute").AsTask().WaitAsync(token);}
        finally{Gate.Release();}
    }
    /// <summary>Smoothly scrolls this element vertically so the given content offset lands near the upper-middle viewport.</summary>
    /// <param name="targetY">Vertical offset in CSS pixels inside the scrollable container.</param>
    /// <param name="token">Cancellation token bounding both lock acquisition and JS invocation.</param>
    public async ValueTask ScrollToCenterAsync(double targetY,CancellationToken token=default)
    {
        if(!double.IsFinite(targetY)||targetY<0)throw new ArgumentOutOfRangeException(nameof(targetY));
        await Gate.WaitAsync(token);
        try{await (await BindAsync(token)).InvokeVoidAsync("scrollCenter",token,targetY).AsTask().WaitAsync(token);}
        finally{Gate.Release();}
    }
    /// <summary>Focuses this native element and selects its text content when supported (e.g. search inputs).</summary>
    /// <param name="token">Optional cancellation token.</param>
    public async ValueTask FocusAndSelectAsync(CancellationToken token=default)
    {
        await Gate.WaitAsync(token);
        try{await (await BindAsync(token)).InvokeVoidAsync("focusSelect",token).AsTask().WaitAsync(token);}
        finally{Gate.Release();}
    }
    async ValueTask<IJSObjectReference> BindAsync(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Disposed,this);
        var element=currentElement();
        if(Handle is not null&&Bound.Equals(element))return Handle;
        if(Handle is not null){await Handle.DisposeAsync();Handle=null;}
        Module??=await javascript.InvokeAsync<IJSObjectReference>("import",token,"./_content/MainProject/ui/element.js").AsTask().WaitAsync(token);
        Handle=await Module.InvokeAsync<IJSObjectReference>("bind",token,element).AsTask().WaitAsync(token);Bound=element;Log("Native element reference bound",Run:IsLogEnabled);
        return Handle;
    }
    public async ValueTask DisposeAsync()
    {
        if(Disposed)return;
        bool entered=false;
        try
        {
            await Gate.WaitAsync();
            entered=true;
            if(Disposed)return;
            Disposed=true;
            try
            {
                if(Handle is not null)await Handle.DisposeAsync();
            }
            catch(Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
            finally
            {
                Handle=null;
                try
                {
                    if(Module is not null)await Module.DisposeAsync();
                }
                catch(Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
                Module=null;
            }
        }
        catch(ObjectDisposedException) { }
        finally
        {
            if(entered)
            {
                try{Gate.Release();}catch(ObjectDisposedException){}
                Gate.Dispose();
            }
        }
    }
}
