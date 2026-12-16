(()=>{
 if(window!==window.top)return;
 const pending=new Map(),listeners=new Map();let seq=0;
 function invoke(cmd,args={}){
   return new Promise((resolve,reject)=>{
     const id=++seq;pending.set(id,{resolve,reject});
     chrome.webview.postMessage({id,cmd,args});
   });
 }
 function listen(evt,fn){
   if(!listeners.has(evt))listeners.set(evt,new Set());
   listeners.get(evt).add(fn);return Promise.resolve(()=>listeners.get(evt).delete(fn));
 }
 chrome.webview.addEventListener('message',({data:m})=>{
   if(m.event){for(const fn of listeners.get(m.event)||[])fn({payload:m.payload});return}
   const p=pending.get(m.id);if(!p)return;pending.delete(m.id);
   m.error?p.reject(m.error):p.resolve(m.result);
 });
 window.__TAURI__={core:{invoke},event:{listen,emit:(event,payload)=>invoke('emit',{event,payload}),
 once:async(evt,fn)=>{let off=await listen(evt,e=>{off();fn(e)});return off}},
 dialog:{ask:(message)=>invoke('ask',{message}),open:opts=>invoke('open',opts),save:opts=>invoke('save',opts)},
 window:{getCurrentWindow:()=>({startResizeDragging:()=>invoke('resize')})}};
 addEventListener('mousedown',e=>{if(e.button===0&&e.target.closest('[data-tauri-drag-region]')&&!e.target.closest('button,input,select,textarea,a'))invoke('drag')});
 addEventListener('error',e=>invoke('log',{text:String(e.message)+' @'+e.lineno}));
 addEventListener('unhandledrejection',e=>invoke('log',{text:String(e.reason)}));
})();
