(() => {
  const panel=document.querySelector('[data-distributed-status]');
  if(!panel)return;
  const phase=panel.dataset.phase,status=panel.querySelector('[data-processing-status]');
  const terminal=new Set(['Confirmed','Cancelled','Failed','Refunded','Processing','Shipped','Delivered','AwaitingPayment','PaymentPending']);
  if(terminal.has(phase))return;
  let attempts=0;
  async function refresh(){
    try{
      const response=await fetch(panel.dataset.distributedStatus,{credentials:'same-origin',headers:{Accept:'application/json'},redirect:'error',cache:'no-store'});
      if(!response.ok)throw new Error('unavailable');
      const order=await response.json();
      if(typeof order.phase!=='string')throw new Error('invalid');
      if(order.phase!==phase){location.reload();return;}
    }catch{status.textContent='Status is temporarily unavailable. Accepted work remains durable; refresh this order later.';return;}
    if(++attempts<20)setTimeout(refresh,1500);
    else status.textContent='Processing is still pending. Use Refresh order to check again; avoid submitting another payment.';
  }
  setTimeout(refresh,1500);
})();
