/* Service Worker propio de Web Push (no es ngsw). Se sirve desde la raiz: /sw-push.js */
self.addEventListener('install', function () { self.skipWaiting(); });
self.addEventListener('activate', function (e) { e.waitUntil(self.clients.claim()); });

self.addEventListener('push', function (e) {
  var d = {};
  try { d = e.data ? e.data.json() : {}; } catch (err) { d = { cuerpo: e.data ? e.data.text() : '' }; }
  d = d || {}; // un payload "null" deserializa a null: evita romper al leer d.titulo
  var titulo = d.titulo || 'Gente 360';
  var opciones = { body: d.cuerpo || '', data: { ruta: d.ruta || '/' } };
  e.waitUntil(self.registration.showNotification(titulo, opciones));
});

self.addEventListener('notificationclick', function (e) {
  e.notification.close();
  var ruta = (e.notification.data && e.notification.data.ruta) || '/';
  // Solo rutas del mismo origen: una ruta a otro origen cae a la raiz (no se abre un destino externo).
  var destino = '/';
  try {
    var u = new URL(ruta, self.location.origin);
    if (u.origin === self.location.origin) destino = u.href;
  } catch (err) { destino = '/'; }
  // Si navigate() falla (algunos navegadores lo rechazan), se abre una ventana nueva para que el clic siempre aterrice.
  function abrir() { return self.clients.openWindow(destino); }
  e.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(function (lista) {
    for (var i = 0; i < lista.length; i++) {
      var c = lista[i];
      if (new URL(c.url).origin === self.location.origin && 'focus' in c) {
        return c.focus().then(function (w) {
          return w && 'navigate' in w ? w.navigate(destino).catch(abrir) : w;
        });
      }
    }
    return abrir();
  }));
});
