// Browser-only geometry and element projection. Component interaction policies live in C#.
export function bind(element) {
    if (!element?.isConnected) throw new Error('The component element is not attached.');
    return {
        bounds() {
            const r = element.getBoundingClientRect();
            return { x:r.x, y:r.y, width:r.width, height:r.height, viewportWidth:innerWidth, viewportHeight:innerHeight };
        },
        position(x,y,mode) { element.style.position=mode; element.style.left=`${x}px`; element.style.top=`${y}px`; },
        scrollCenter(targetY) {
            const top = Math.max(0, targetY - element.clientHeight * 0.42);
            element.scrollTo({ top, behavior: 'smooth' });
        },
        focusSelect() {
            element.focus({ preventScroll: true });
            if (typeof element.select === 'function') element.select();
        }
    };
}
export function observeViewport(callback) {
    let active=true, scheduled=false;
    const notify=()=>{
        if(!active||scheduled)return;
        scheduled=true;
        requestAnimationFrame(()=>{
            scheduled=false;
            if(active)callback.invokeMethodAsync('ViewportChanged').catch(error=>{if(active)console.error(error);});
        });
    };
    const onScroll=(event)=>{
        if(event.target instanceof Element && event.target.closest('.core-popup-surface.anchored-surface'))return;
        notify();
    };
    window.addEventListener('resize',notify);
    window.addEventListener('blur',notify);
    window.addEventListener('scroll',onScroll,{capture:true,passive:true});
    return {
        dispose(){
            active=false;
            window.removeEventListener('resize',notify);
            window.removeEventListener('blur',notify);
            window.removeEventListener('scroll',onScroll,true);
        }
    };
}
