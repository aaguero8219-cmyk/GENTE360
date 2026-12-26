import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '@env/environment';
import { SesionStore } from '@core/auth/sesion.store';
import { InstitucionActualService } from './institucion-actual.service';
import { TerminologiaService } from './terminologia.service';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const URL = `${environment.apiBase}/me/institucion`;
const cuerpo = {
  nombre: 'Muni X', tipo: 'Publico', codigo: 'mx',
  terminologiaJson: '{"persona":"colaborador","personas":"colaboradores"}',
  marcaJson: '{"colorPrimario":"#112233","colorSecundario":"#445566"}',
  modulosJson: '["expediente"]',
};

describe('InstitucionActualService', () => {
  let http: HttpTestingController;
  let sesion: SesionStore;

  beforeEach(() => {
    localStorage.clear();
    document.body.removeAttribute('style');
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    sesion = TestBed.inject(SesionStore);
  });
  afterEach(() => http.verify());

  it('al iniciar sesion aplica la marca de la institucion y expone la terminologia', async () => {
    const inst = TestBed.inject(InstitucionActualService);
    const term = TestBed.inject(TerminologiaService);
    expect(term.t('persona')).toBe('persona'); // por defecto
    sesion.entrar(jwt({ sub: '1', institucion_id: '7' }));
    TestBed.tick();
    http.expectOne(URL).flush(cuerpo);
    await new Promise((r) => setTimeout(r));
    expect(inst.nombre()).toBe('Muni X');
    expect(document.body.style.getPropertyValue('--color-primario')).toBe('#112233');
    expect(term.t('persona')).toBe('colaborador');
    expect(term.plural('persona')).toBe('colaboradores');
    expect(term.mayus('persona')).toBe('Colaborador');
  });

  it('admin de plataforma (sin institucion) no consulta nada', () => {
    TestBed.inject(InstitucionActualService);
    sesion.entrar(jwt({ sub: '1', role: 'admin_plataforma' }));
    TestBed.tick();
    http.expectNone(URL);
  });

  it('204 (sin institucion) deja los valores por defecto', async () => {
    const inst = TestBed.inject(InstitucionActualService);
    sesion.entrar(jwt({ sub: '1', institucion_id: '7' }));
    TestBed.tick();
    http.expectOne(URL).flush(null, { status: 204, statusText: 'No Content' });
    await new Promise((r) => setTimeout(r));
    expect(inst.nombre()).toBe('');
    expect(document.body.style.getPropertyValue('--color-primario')).toBe('');
  });

  it('si falla la lectura no rompe y usa los valores por defecto', async () => {
    const inst = TestBed.inject(InstitucionActualService);
    const term = TestBed.inject(TerminologiaService);
    sesion.entrar(jwt({ sub: '1', institucion_id: '7' }));
    TestBed.tick();
    http.expectOne(URL).flush('x', { status: 500, statusText: 'Error' });
    await new Promise((r) => setTimeout(r));
    expect(inst.nombre()).toBe('');
    expect(term.t('persona')).toBe('persona');
  });

  it('JSON invalido en terminologia o marca se ignora', async () => {
    const term = TestBed.inject(TerminologiaService);
    TestBed.inject(InstitucionActualService);
    sesion.entrar(jwt({ sub: '1', institucion_id: '7' }));
    TestBed.tick();
    http.expectOne(URL).flush({ ...cuerpo, terminologiaJson: '{no', marcaJson: '[1]' });
    await new Promise((r) => setTimeout(r));
    expect(term.t('persona')).toBe('persona');
    expect(document.body.style.getPropertyValue('--color-primario')).toBe('');
  });

  it('al cerrar sesion se limpia la marca', async () => {
    TestBed.inject(InstitucionActualService);
    sesion.entrar(jwt({ sub: '1', institucion_id: '7' }));
    TestBed.tick();
    http.expectOne(URL).flush(cuerpo);
    await new Promise((r) => setTimeout(r));
    sesion.salir();
    TestBed.tick();
    expect(document.body.style.getPropertyValue('--color-primario')).toBe('');
  });

  it('listo espera la lectura en curso y expone los modulos', async () => {
    const inst = TestBed.inject(InstitucionActualService);
    sesion.entrar(jwt({ sub: '1', institucion_id: '7' }));
    // Antes de que corra el efecto (recarga de pagina): listo() inicia la lectura y la espera.
    let resuelto = false;
    const p = inst.listo().then(() => { resuelto = true; });
    TestBed.tick();
    http.expectOne(URL).flush({ ...cuerpo, modulosJson: '["expediente","planillas"]' });
    await p;
    expect(resuelto).toBe(true);
    expect(inst.modulos()).toEqual(['expediente', 'planillas']);
    await inst.listo(); // con datos ya no consulta
  });
});
