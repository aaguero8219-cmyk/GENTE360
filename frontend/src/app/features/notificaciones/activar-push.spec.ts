import { TestBed } from '@angular/core/testing';
import { PushApi } from '@core/api/notificaciones.api';
import { PushService, urlBase64ToUint8Array } from '@core/notificaciones/push.service';
import { ActivarPushComponent } from './activar-push';

describe('Web Push', () => {
  const posts: unknown[] = [];
  const borrados: string[] = [];
  let claveApi: string | null = 'AQID-w';
  let fallaSuscribir = false;
  let desuscritoNavegador = 0;
  const apiMock = {
    clavePublica: async () => claveApi,
    suscribir: async (s: unknown) => { if (fallaSuscribir) throw new Error('500 al registrar en el servidor'); posts.push(s); },
    desuscribir: async (e: string) => { borrados.push(e); },
  };
  const subscribeLlamadas: { userVisibleOnly: boolean; applicationServerKey: Uint8Array }[] = [];
  let permiso: NotificationPermission = 'granted';
  let subActual: { endpoint: string; toJSON: () => unknown; unsubscribe: () => Promise<boolean> } | null = null;
  const win = window as unknown as Record<string, unknown>;
  const guardado: Record<string, PropertyDescriptor | undefined> = {};

  function instalar(conPush: boolean) {
    const sub = { endpoint: 'https://push/x', toJSON: () => ({ keys: { p256dh: 'P', auth: 'A' } }), unsubscribe: async () => { desuscritoNavegador++; subActual = null; return true; } };
    const pushManager = {
      subscribe: async (o: { userVisibleOnly: boolean; applicationServerKey: Uint8Array }) => { subscribeLlamadas.push(o); subActual = sub; return sub; },
      getSubscription: async () => subActual,
    };
    const reg = { pushManager };
    guardado['sw'] = Object.getOwnPropertyDescriptor(navigator, 'serviceWorker');
    Object.defineProperty(navigator, 'serviceWorker', {
      configurable: true,
      value: { register: async () => reg, ready: Promise.resolve(reg), getRegistration: async () => reg },
    });
    guardado['PushManager'] = Object.getOwnPropertyDescriptor(window, 'PushManager');
    guardado['Notification'] = Object.getOwnPropertyDescriptor(window, 'Notification');
    if (conPush) win['PushManager'] = class {}; else delete win['PushManager'];
    win['Notification'] = { get permission() { return permiso; }, requestPermission: async () => permiso };
  }

  beforeEach(() => {
    posts.length = 0; borrados.length = 0; subscribeLlamadas.length = 0; subActual = null; permiso = 'granted'; claveApi = 'AQID-w';
    fallaSuscribir = false; desuscritoNavegador = 0;
    TestBed.configureTestingModule({ providers: [{ provide: PushApi, useValue: apiMock }] });
  });
  afterEach(() => {
    for (const k of ['PushManager', 'Notification']) {
      if (guardado[k]) Object.defineProperty(window, k, guardado[k]!); else delete win[k];
    }
    if (guardado['sw']) Object.defineProperty(navigator, 'serviceWorker', guardado['sw']);
    else delete (navigator as unknown as Record<string, unknown>)['serviceWorker'];
  });

  it('convierte base64url a Uint8Array', () => {
    expect(Array.from(urlBase64ToUint8Array('AQID-w'))).toEqual([1, 2, 3, 251]);
  });

  it('permiso concedido: suscribe con la clave VAPID y envia la suscripcion', async () => {
    instalar(true);
    const s = TestBed.inject(PushService);
    await s.activar();
    expect(subscribeLlamadas.length).toBe(1);
    expect(subscribeLlamadas[0].userVisibleOnly).toBe(true);
    expect(Array.from(subscribeLlamadas[0].applicationServerKey)).toEqual([1, 2, 3, 251]);
    expect(posts).toEqual([{ endpoint: 'https://push/x', claveP256dh: 'P', claveAuth: 'A', agente: navigator.userAgent }]);
    expect(s.estado()).toBe('activo');
  });

  it('si el POST al servidor falla tras suscribir, deshace la suscripcion del navegador (no queda huerfana)', async () => {
    instalar(true);
    fallaSuscribir = true;
    const s = TestBed.inject(PushService);
    await s.activar();
    expect(subscribeLlamadas.length).toBe(1); // llego a suscribir en el navegador
    expect(posts.length).toBe(0);             // el servidor nunca la registro
    expect(desuscritoNavegador).toBe(1);      // se deshizo la suscripcion huerfana
    expect(s.estado()).toBe('inactivo');
    expect(s.error()).not.toBe('');
  });

  it('desactivar borra la suscripcion en el servidor y en el navegador', async () => {
    instalar(true);
    const s = TestBed.inject(PushService);
    await s.activar();
    await s.desactivar();
    expect(borrados).toEqual(['https://push/x']);
    expect(s.estado()).toBe('inactivo');
  });

  it('permiso denegado: no lanza y queda en denegado', async () => {
    instalar(true);
    permiso = 'denied';
    const s = TestBed.inject(PushService);
    await expect(s.activar()).resolves.toBeUndefined();
    expect(s.estado()).toBe('denegado');
    expect(subscribeLlamadas.length).toBe(0);
  });

  it('servidor sin VAPID (204): estado sin-configurar y no suscribe', async () => {
    instalar(true);
    claveApi = null;
    const s = TestBed.inject(PushService);
    await s.activar();
    expect(s.estado()).toBe('sin-configurar');
    expect(subscribeLlamadas.length).toBe(0);
  });

  it('sin soporte: estado no-soportado y el toggle queda deshabilitado', async () => {
    instalar(false);
    const s = TestBed.inject(PushService);
    await expect(s.activar()).resolves.toBeUndefined();
    expect(s.estado()).toBe('no-soportado');
    const f = TestBed.createComponent(ActivarPushComponent);
    await f.whenStable();
    f.detectChanges();
    const btn = f.nativeElement.querySelector('#activar-push') as HTMLButtonElement;
    expect(btn.disabled).toBe(true);
    expect(f.nativeElement.querySelector('#push-msg').textContent).toContain('no admite');
  });

  it('con soporte el toggle esta habilitado y activa al hacer clic', async () => {
    instalar(true);
    const f = TestBed.createComponent(ActivarPushComponent);
    await f.whenStable();
    f.detectChanges();
    const btn = f.nativeElement.querySelector('#activar-push') as HTMLButtonElement;
    expect(btn.disabled).toBe(false);
    btn.click();
    await new Promise((r) => setTimeout(r, 10));
    f.detectChanges();
    expect(TestBed.inject(PushService).estado()).toBe('activo');
    expect(btn.textContent).toContain('Desactivar');
  });
});
