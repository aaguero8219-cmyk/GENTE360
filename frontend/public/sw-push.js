/* Service Worker propio de Web Push (no es ngsw). Se sirve desde la raiz: /sw-push.js */
self.addEventListener('install', function () { self.skipWaiting(); });
self.addEventListener('activate', function (e) { e.waitUntil(self.clients.claim()); });

self.addEventListener('push', function (e) {
  var d = {};
  try { d = e.data ? e.data.json() : {}; } catch (err) { d = { cuerpo: e.data ? e.data.text() : '' }; }
  var titulo = d.titulo || 'Gente 360';
  var opciones = { body: d.cuerpo || '', data: { ruta: d.ruta || '/' } };
  e.waitUntil(self.registration.showNotification(titulo, opciones));
});

self.addEventListener('notificationclick', function (e) {
  e.notification.close();
  var ruta = (e.notification.data && e.notification.data.ruta) || '/';
  var destino = new URL(ruta, self.location.origin).href;
  e.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(function (lista) {
    for (var i = 0; i < lista.length; i++) {
      var c = lista[i];
      if (new URL(c.url).origin === self.location.origin && 'focus' in c) {
        return c.focus().then(function (w) { return w && 'navigate' in w ? w.navigate(destino) : w; });
      }
    }
    return self.clients.openWindow(destino);
  }));
});
