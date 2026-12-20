import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CatalogosComponent } from './catalogos';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/catalogos`;

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const unidades = [
  { id: 1, codigo: 'DIR', nombre: 'Direcci\u00f3n', padreId: null, jefaturaPersonaId: null, activo: true },
  { id: 2, codigo: 'TI', nombre: 'Tecnolog\u00eda', padreId: 1, jefaturaPersonaId: null, activo: true },
  { id: 3, codigo: 'RH', nombre: 'Recursos Humanos', padreId: 1, jefaturaPersonaId: null, activo: true },
  { id: 4, codigo: 'DEV', nombre: 'Desarrollo', padreId: 2, jefaturaPersonaId: null, activo: true },
];

describe('Catalogos', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function esperar(f: { whenStable(): Promise<unknown> }) {
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
  }

  async function abrir(token: object) {
    TestBed.inject(SesionStore).entrar(jwt(token));
    const f = TestBed.createComponent(CatalogosComponent);
    await f.whenStable();
    http.expectOne(`${base}/unidades`).flush(unidades);
    await esperar(f);
    return f;
  }

  const botones = (el: HTMLElement) => [...el.querySelectorAll('button')].map((b) => b.textContent?.trim() ?? '');
  const boton = (el: HTMLElement, texto: string) => [...el.querySelectorAll('button')].find((b) => b.textContent?.includes(texto))!;

  it('Catalogo_sin_permiso_oculta_edicion', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['consulta'] });
    const el = f.nativeElement as HTMLElement;
    // el arbol se ve (lectura), sin controles de escritura
    expect(el.textContent).toContain('Recursos Humanos');
    const txt = botones(el).join('|');
    expect(txt).not.toContain('Nueva');
    expect(txt).not.toContain('Editar');
    expect(txt).not.toContain('Desactivar');
  });

  it('Con_permiso_catalogos_editar_muestra_edicion', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['consulta'], permisos: ['catalogos.editar'] });
    const txt = botones(f.nativeElement as HTMLElement).join('|');
    expect(txt).toContain('Nueva');
    expect(txt).toContain('Editar');
  });

  it('Marcador_asterisco_de_admin_muestra_edicion', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['admin'], permisos: ['*'] });
    expect(botones(f.nativeElement as HTMLElement).join('|')).toContain('Nueva');
  });

  it('Claim_sin_catalogos_editar_oculta_edicion_aunque_el_rol_sea_admin', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['admin'], permisos: ['personas.ver'] });
    const txt = botones(f.nativeElement as HTMLElement).join('|');
    expect(txt).not.toContain('Nueva');
    expect(txt).not.toContain('Editar');
  });

  it('Unidades_se_muestran_como_arbol_con_sangria', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['admin'] });
    const filas = [...(f.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('tbody tr')];
    expect(filas.map((r) => r.dataset['nivel'])).toEqual(['0', '1', '1', '2']);
    // hijos ordenados por codigo (RH antes de TI); el nieto DEV queda bajo TI
    expect(filas[1].textContent).toContain('Recursos Humanos');
    expect(filas[2].textContent).toContain('Tecnolog\u00eda');
    expect(filas[3].textContent).toContain('Desarrollo');
  });

  it('Admin_crea_tipo_documental', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['admin'] });
    const el = f.nativeElement as HTMLElement;
    [...el.querySelectorAll<HTMLElement>('[role="tab"]')].find((b) => b.textContent?.includes('Tipos documentales'))!.click();
    await f.whenStable();
    http.expectOne(`${base}/tipos-documentales`).flush([]);
    await esperar(f);
    boton(el, 'Nuevo').click();
    await f.whenStable();
    const set = (id: string, v: string) => {
      const i = el.querySelector<HTMLInputElement>('#' + id)!;
      i.value = v;
      i.dispatchEvent(new Event('input'));
    };
    set('cat-codigo', 'PROF');
    set('cat-nombre', 'Profesional');
    boton(el, 'Guardar').click();
    const r = http.expectOne(`${base}/tipos-documentales`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ codigo: 'PROF', nombre: 'Profesional', activo: true });
    r.flush({ id: 9, codigo: 'PROF', nombre: 'Profesional', activo: true });
    await esperar(f);
    http.expectOne(`${base}/tipos-documentales`).flush([{ id: 9, codigo: 'PROF', nombre: 'Profesional', activo: true }]);
    await esperar(f);
    expect(el.textContent).toContain('Profesional');
  });

  it('Clases_de_puesto_ya_no_se_administran_aqui', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['admin'] });
    expect((f.nativeElement as HTMLElement).textContent).not.toContain('Clases de puesto');
  });

  it('Desactivar_pide_confirmacion', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['admin'] });
    const el = f.nativeElement as HTMLElement;
    const conf = vi.spyOn(window, 'confirm').mockReturnValue(false);
    boton(el, 'Desactivar').click();
    http.expectNone(`${base}/unidades/1`);
    conf.mockReturnValue(true);
    boton(el, 'Desactivar').click();
    http.expectOne(`${base}/unidades/1`).flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/unidades`).flush(unidades);
    await esperar(f);
    conf.mockRestore();
  });

  it('Conflicto_409_al_guardar_muestra_el_mensaje', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['admin'] });
    const el = f.nativeElement as HTMLElement;
    boton(el, 'Nueva').click();
    await f.whenStable();
    const set = (id: string, v: string) => {
      const i = el.querySelector<HTMLInputElement>('#' + id)!;
      i.value = v;
      i.dispatchEvent(new Event('input'));
    };
    set('cat-codigo', 'DIR');
    set('cat-nombre', 'Otra');
    boton(el, 'Guardar').click();
    http.expectOne(`${base}/unidades`).flush({ error: 'Ya existe un registro con ese c\u00f3digo.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('Ya existe un registro con ese c\u00f3digo.');
  });
});
