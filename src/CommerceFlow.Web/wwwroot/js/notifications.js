(() => {
  const badge = document.querySelector('[data-notification-badge]');
  if (!badge || !window.signalR) return;
  let refreshing = false;
  const refresh = async () => {
    if (refreshing) return;
    refreshing = true;
    try {
      const response = await fetch('/Notifications/Count', {credentials:'same-origin',cache:'no-store',redirect:'error'});
      if (!response.ok) throw new Error('unavailable');
      const data = await response.json();
      badge.textContent = Number.isSafeInteger(data.unread) && data.unread >= 0 ? String(data.unread) : '';
      const status = document.querySelector('[data-notification-connection]');
      if (status) status.textContent = 'Updates available. Refresh the inbox to read the latest details.';
    } catch {
      badge.textContent = '';
      const status = document.querySelector('[data-notification-connection]');
      if (status) status.textContent = 'Live updates unavailable. You can still refresh your inbox manually.';
    } finally { refreshing = false; }
  };
  const connection = new signalR.HubConnectionBuilder().configureLogging(signalR.LogLevel.None).withUrl('/hubs/notifications').withAutomaticReconnect([0,2000,5000,10000]).build();
  connection.on('refresh', refresh);
  connection.onreconnected(() => { badge.dataset.connection='connected'; return refresh(); });
  connection.onclose(() => { badge.dataset.connection='disconnected'; const status = document.querySelector('[data-notification-connection]'); if (status) status.textContent = 'Disconnected. Refresh your inbox or sign in again.'; });
  connection.start().then(() => { badge.dataset.connection='connected'; return refresh(); }).catch(() => { const status = document.querySelector('[data-notification-connection]'); if (status) status.textContent = 'Live updates unavailable. Use Refresh notifications.'; });
})();
