import { ApplicationInitStatus } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TemaService } from './tema.service';
// Import ESTATICO: cargar app.config (todas las rutas) dentro de la prueba con await import() tardaba mas de 5 s con la
// suite completa; la prueba vencia pero seguia corriendo y configuraba TestBed en medio de OTROS archivos de spec,
// contaminandolos ("Cannot configure the test module when the test module has already been instantiated").
import { appConfig } from '../../app.config';

const CLAVE = 'g360-prefs';

describe('TemaService', () => {
  beforeEach(() => {
    localStorage.clear();
    document.body.className = '';
    TestBed.resetTestingModule();
  });

  afterEach(() => TestBed.resetTestingModule());

  it('setear modo oscuro aplica la clase al body y persiste', () => {
    const svc = TestBed.inject(TemaService);
    svc.setModo('oscuro');
    expect(document.body.classList.contains('oscuro')).toBe(true);
    expect(svc.modo()).toBe('oscuro');
    expect(JSON.parse(localStorage.getItem(CLAVE)!).modo).toBe('oscuro');
    svc.setModo('');
    expect(document.body.classList.contains('oscuro')).toBe(false);
  });

  it('lee las preferencias guardadas al iniciar y las aplica', () => {
    localStorage.setItem(CLAVE, JSON.stringify({ marca: 'tema-uva', modo: 'oscuro', densidad: 'densa', radio: 'r-recto' }));
    const svc = TestBed.inject(TemaService);
    svc.aplicar();
    expect(svc.marca()).toBe('tema-uva');
    const c = document.body.classList;
    expect(c.contains('tema-uva') && c.contains('oscuro') && c.contains('densa') && c.contains('r-recto')).toBe(true);
  });

  it('cambiar marca reemplaza la clase anterior', () => {
    const svc = TestBed.inject(TemaService);
    svc.setMarca('tema-uva');
    svc.setMarca('tema-ifam');
    expect(document.body.classList.contains('tema-uva')).toBe(false);
    expect(document.body.classList.contains('tema-ifam')).toBe(true);
  });

  it('tolera localStorage con JSON invalido o que lanza error', () => {
    localStorage.setItem(CLAVE, '{no-json');
    expect(TestBed.inject(TemaService).modo()).toBe('');
    TestBed.resetTestingModule();
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('privado'); });
    const svc = TestBed.inject(TemaService);
    expect(() => svc.setModo('oscuro')).not.toThrow();
    expect(document.body.classList.contains('oscuro')).toBe(true);
    vi.restoreAllMocks();
  });

  it('ignora valores manipulados de g360-prefs (lista blanca)', () => {
    localStorage.setItem(CLAVE, JSON.stringify({ marca: 'tema uva', modo: 'x y', densidad: 5, radio: 'r-recto' }));
    const svc = TestBed.inject(TemaService);
    expect(svc.marca()).toBe('');
    expect(svc.modo()).toBe('');
    expect(svc.densidad()).toBe('');
    expect(svc.radio()).toBe('r-recto');
    expect(() => svc.aplicar()).not.toThrow();
  });

  it('app.config aplica el tema guardado al arrancar (antes del shell)', async () => {
    localStorage.setItem(CLAVE, JSON.stringify({ modo: 'oscuro' }));
    TestBed.configureTestingModule({ providers: appConfig.providers });
    TestBed.inject(TemaService);
    await TestBed.inject(ApplicationInitStatus).donePromise;
    expect(document.body.classList.contains('oscuro')).toBe(true);
  });
});
