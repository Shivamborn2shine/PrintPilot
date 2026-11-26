function e(e,t){let n=URL.createObjectURL(e),r=document.createElement(`a`);r.href=n,r.download=t,document.body.appendChild(r),r.click(),document.body.removeChild(r),setTimeout(()=>URL.revokeObjectURL(n),1e4)}async function t(e,t,n){if(window.electronAPI)try{if(e.type.startsWith(`image/`)||/\.(jpg|jpeg|png|webp|gif|svg)$/i.test(t)){let n=`<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8">
  <title>${t}</title>
  <style>
    @page { size: auto; margin: 0; }
    html, body { margin: 0; padding: 0; width: 100%; height: 100%; display: flex; align-items: center; justify-content: center; background: #fff; }
    img { max-width: 100%; max-height: 100vh; object-fit: contain; }
  </style>
</head>
<body>
  <img src="${await new Promise((t,n)=>{let r=new FileReader;r.onloadend=()=>t(r.result),r.onerror=n,r.readAsDataURL(e)})}" />
</body>
</html>`,r=t.replace(/\.[^/.]+$/,``)+`.pdf`;await window.electronAPI.openPdfInViewer(n,r);return}let n=new Uint8Array(await e.arrayBuffer());await window.electronAPI.openPdfBufferInViewer(n,t);return}catch(e){console.error(`Open in system PDF viewer failed:`,e),n?.(e);return}r(e,n)}async function n(e,t,n,r){if(window.electronAPI)try{await window.electronAPI.openPdfInViewer(e,t);return}catch(e){console.error(`Open in system PDF viewer failed:`,e),r?.(e)}n()}function r(e,t){let n=URL.createObjectURL(e),r=document.createElement(`iframe`);r.style.cssText=`position:fixed;left:-9999px;top:-9999px;width:1px;height:1px;`,r.src=n,document.body.appendChild(r),r.onload=()=>{try{r.contentWindow?.focus(),r.contentWindow?.print()}catch(e){console.error(`Frame print failed:`,e),t?.(e)}setTimeout(()=>{document.body.contains(r)&&document.body.removeChild(r),URL.revokeObjectURL(n)},6e4)}}export{n,e as r,t};