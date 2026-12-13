import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { PortalComponent } from './portal';
import { environment } from '@env/environment';

const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const base = `${environment.apiBase}/me/mfa`;

describe('Portal (MFA)', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const texto = (f: { nativeElement: unknown }) => ((f.nativeElement as HTMLElement).textContent ?? '');
  const el = <T extends HTMLElement>(f: { nativeElement: unknown }, sel: string) => (f.nativeElement as HTMLElement).querySelector<T>(sel)!;

  const RESUMEN = {
    persona: { id: 7, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-1111-1111', nombre: 'Ana', primerApellido: 'Mora', segundoApellido: 'Soto', estado: 'Activo', fechaIngreso: '2015-03-01', fechaBaseAntiguedad: '2015-03-01' },
    fecha: '2026-12-01',
    nombramientoVigente: { id: 1, puesto: 'Analista de Sistemas', clase: 'Profesional 2', jornada: 'Completa', condicion: 'Propiedad', vigenciaDesde: '2015-03-01' },
    antiguedad: { anios: 11, meses: 9, semanas: 0, dias: 0, diasTotales: 4300, diasNoComputables: 0 },
    atestados: { grados: 1, certificaciones: 2, capacitaciones: 0, experiencias: 0, idiomas: 0, total: 3, porEstado: { Verificado: 3 } },
    documentos: 4,
  };

  async function abrir(habilitado: boolean, expediente: 'ok' | 409 = 'ok') {
    const f = TestBed.createComponent(PortalComponent);
    await f.whenStable();
    http.expectOne(base).flush({ habilitado });
    http.expectOne(`${environment.apiBase}/me/vacaciones/saldo`).flush({ periodos: [], totalDisponible: 10, reservado: 5, tienePrograma: true, solicitudes: [] });
    const re = http.expectOne(`${environment.apiBase}/me/expediente`);
    if (expediente === 'ok') re.flush(RESUMEN);
    else re.flush({ title: 'Su usuario no est\u00e1 ligado a una persona.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    return f;
  }

  async function enrolar() {
    const f = await abrir(false);
    el(f, '#activar').click();
    await f.whenStable();
    http.expectOne(`${base}/iniciar`).flush({ secretoBase32: 'ABCDEFGHIJKLMNOP', uriProvisionamiento: 'otpauth://totp/x?secret=ABCDEFGHIJKLMNOP' });
    await tick(f);
    f.detectChanges();
    return f;
  }

  function escribirCodigo(f: { nativeElement: unknown }, v: string) {
    const i = el<HTMLInputElement>(f, '#codigo');
    i.value = v;
    i.dispatchEvent(new Event('input'));
  }

  it('Portal_muestra_el_saldo_de_vacaciones_con_enlace', async () => {
    const f = await abrir(false);
    expect(el(f, '#saldo-vac').textContent).toContain('10');
    expect(el<HTMLAnchorElement>(f, '#ir-vacaciones').getAttribute('href')).toBe('/mis-vacaciones');
  });

  it('Portal_muestra_la_tarjeta_Mi_expediente_con_resumen_y_enlace', async () => {
    const f = await abrir(false);
    expect(el(f, '#exp-nombre').textContent).toContain('Ana Mora Soto');
    const t = el(f, '#mi-expediente').textContent ?? '';
    expect(t).toContain('Analista de Sistemas');
    expect(t).toContain('11 a\u00f1os');
    expect(t).toContain('9 meses');
    expect(el(f, '#exp-atestados').textContent).toContain('3');
    expect(el<HTMLAnchorElement>(f, '#ir-expediente').getAttribute('href')).toBe('/mi-expediente');
  });

  it('Portal_con_409_en_expediente_muestra_aviso_y_no_rompe', async () => {
    const f = await abrir(false, 409);
    expect(el(f, '#exp-aviso')).toBeTruthy();
    expect((f.nativeElement as HTMLElement).querySelector('#exp-nombre')).toBeNull();
    expect(el(f, '#saldo-vac').textContent).toContain('10');
    expect(texto(f)).toContain('Activar la autenticaci\u00f3n en dos pasos');
  });

  it('Portal_inactivo_ofrece_activar', async () => {
    const f = await abrir(false);
    expect(texto(f)).toContain('Activar la autenticaci\u00f3n en dos pasos');
  });

  it('Portal_activo_muestra_estado_y_desactivar', async () => {
    const f = await abrir(true);
    expect(texto(f)).toContain('La verificaci\u00f3n en dos pasos est\u00e1 activa');
    expect(texto(f)).toContain('Desactivar');
  });

  it('Portal_iniciar_muestra_secreto_formateado_y_uri', async () => {
    const f = await enrolar();
    expect(texto(f)).toContain('ABCD EFGH IJKL MNOP');
    expect(texto(f)).toContain('otpauth://totp/x?secret=ABCDEFGHIJKLMNOP');
  });

  it('Portal_confirmar_envia_codigo_y_queda_activo', async () => {
    const f = await enrolar();
    escribirCodigo(f, '123456');
    f.detectChanges();
    el(f, '#confirmar').click();
    await f.whenStable();
    const r = http.expectOne(`${base}/confirmar`);
    expect(r.request.body).toEqual({ codigo: '123456' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await tick(f);
    f.detectChanges();
    expect(texto(f)).toContain('La verificaci\u00f3n en dos pasos est\u00e1 activa');
    expect(texto(f)).not.toContain('ABCD EFGH');
  });

  it('Portal_confirmar_con_400_muestra_codigo_invalido', async () => {
    const f = await enrolar();
    escribirCodigo(f, '000000');
    f.detectChanges();
    el(f, '#confirmar').click();
    await f.whenStable();
    http.expectOne(`${base}/confirmar`)
      .flush({ title: 'El c\u00f3digo no es v\u00e1lido.' }, { status: 400, statusText: 'Bad Request' });
    await tick(f);
    f.detectChanges();
    expect(texto(f)).toContain('El c\u00f3digo no es v\u00e1lido.');
  });

  it('Portal_desactivar_envia_codigo', async () => {
    const f = await abrir(true);
    el(f, '#desactivar').click();
    f.detectChanges();
    escribirCodigo(f, '654321');
    f.detectChanges();
    el(f, '#confirmar-desactivar').click();
    await f.whenStable();
    const r = http.expectOne(`${base}/desactivar`);
    expect(r.request.body).toEqual({ codigo: '654321' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await tick(f);
    f.detectChanges();
    expect(texto(f)).toContain('Activar la autenticaci\u00f3n en dos pasos');
  });

  it('Portal_desactivar_con_409_muestra_conflicto', async () => {
    const f = await abrir(true);
    el(f, '#desactivar').click();
    f.detectChanges();
    escribirCodigo(f, '654321');
    f.detectChanges();
    el(f, '#confirmar-desactivar').click();
    await f.whenStable();
    http.expectOne(`${base}/desactivar`).flush({ title: 'MFA no est\u00e1 habilitado.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(texto(f)).toContain('MFA no est\u00e1 habilitado.');
  });

  it('Portal_cambia_la_clave_y_guarda_el_token_nuevo', async () => {
    const f = await abrir(false);
    const poner = (id: string, v: string) => { const i = el<HTMLInputElement>(f, id); i.value = v; i.dispatchEvent(new Event('input')); };
    poner('#clave-actual', 'vieja');
    poner('#clave-nueva', 'NuevaClave123');
    poner('#clave-confirmar', 'NuevaClave123');
    await f.whenStable();
    f.detectChanges();
    el(f, '#cambiar-clave').click();
    await f.whenStable();
    const r = http.expectOne(`${environment.apiBase}/me/clave`);
    expect(r.request.body).toEqual({ claveActual: 'vieja', claveNueva: 'NuevaClave123' });
    r.flush({ token: 'tok.nuevo.x' });
    await tick(f);
    f.detectChanges();
    expect(texto(f)).toContain('actualizada');
  });
});
