import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MisDatosComponent, construirCambios } from './mis-datos';
import { environment } from '@env/environment';

const api = environment.apiBase;
const URL = `${api}/me/actualizaciones`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const sol = (id: number, estado: string) => ({
  id, personaId: 7, estado, cambios: { Nombre: 'Anita' }, valoresAnteriores: { Nombre: 'Ana' },
  justificacion: null, fechaCreacion: '2026-12-01T10:00:00Z', motivoResolucion: null,
});
const vacio = { nombre: '', primerApellido: '', segundoApellido: '', fechaNacimiento: '', tipoIdentificacion: '', numeroIdentificacion: '', estadoCivil: '', nacionalidad: '', sexo: '', contactos: [], beneficiarios: [], dependientes: null };

describe('construirCambios', () => {
  it('Solo_incluye_lo_llenado', () => {
    expect(construirCambios({ ...vacio, nombre: ' Ana ' }).cambios).toEqual({ nombre: 'Ana' });
  });
  it('Exige_al_menos_un_cambio', () => {
    expect(construirCambios(vacio).error).toContain('al menos un dato');
  });
  it('Rechaza_tipo_de_identificacion_invalido', () => {
    expect(construirCambios({ ...vacio, tipoIdentificacion: 'Otro' }).error).toContain('tipo de identificaci\u00f3n');
  });
  it('Bloquea_porcentajes_que_superan_100', () => {
    const b = (p: number) => ({ nombre: 'X', identificacion: '1', parentesco: 'Hijo', porcentaje: p });
    expect(construirCambios({ ...vacio, beneficiarios: [b(60), b(50)] }).error).toContain('100');
    expect(construirCambios({ ...vacio, beneficiarios: [b(60), b(40)] }).cambios?.beneficiarios?.length).toBe(2);
  });
});

describe('construirCambios dependientes', () => {
  const dep = { nombre: 'Luis', tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-111', parentesco: 'hijo', fechaNacimiento: null, esCargaFamiliar: true, tieneDiscapacidad: false };
  it('Sin_tocar_se_omite', () => {
    expect(construirCambios({ ...vacio, nombre: 'Ana', dependientes: null }).cambios).toEqual({ nombre: 'Ana' });
  });
  it('Editor_vaciado_envia_lista_vacia', () => {
    expect(construirCambios({ ...vacio, dependientes: [] }).cambios).toEqual({ dependientes: [] });
  });
  it('Lista_poblada_se_envia', () => {
    expect(construirCambios({ ...vacio, dependientes: [dep] }).cambios?.dependientes).toEqual([dep]);
  });
});

describe('MisDatos', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => {
    http.match(`${api}/me/dependientes`).forEach(r => r.flush([]));
    http.verify();
  });

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const q = (f: { nativeElement: unknown }, s: string) => el(f).querySelector<HTMLInputElement>(s)!;
  function poner(f: { nativeElement: unknown }, sel: string, v: string) {
    const i = q(f, sel);
    i.value = v;
    i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
  }
  async function abrir(historial: object[] = []) {
    const f = TestBed.createComponent(MisDatosComponent);
    await f.whenStable();
    http.expectOne(URL).flush(historial);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Envia_la_solicitud_con_los_cambios', async () => {
    const f = await abrir();
    poner(f, '#nombre', 'Anita');
    poner(f, '#just', 'Correccion');
    await f.whenStable();
    q(f, 'button[name="enviar"]').click();
    const r = http.expectOne(URL);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ cambios: { nombre: 'Anita' }, justificacion: 'Correccion' });
    r.flush(sol(1, 'Solicitada'));
    await tick(f);
    http.expectOne(URL).flush([sol(1, 'Solicitada')]);
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('pendiente de aprobaci\u00f3n');
    expect(el(f).textContent).toContain('Anita');
  });

  it('Bloquea_el_envio_si_los_porcentajes_superan_100', async () => {
    const f = await abrir();
    q(f, 'button[name="agregar-beneficiario"]').click();
    q(f, 'button[name="agregar-beneficiario"]').click();
    f.detectChanges();
    await f.whenStable();
    poner(f, 'input[aria-label="Porcentaje del beneficiario 1"]', '70');
    poner(f, 'input[aria-label="Porcentaje del beneficiario 2"]', '40');
    await f.whenStable();
    f.detectChanges();
    expect(el(f).querySelector('#suma')!.textContent).toContain('110%');
    expect(q(f, 'button[name="enviar"]').disabled).toBe(true);
  });

  it('Muestra_la_pendiente_y_permite_cancelar', async () => {
    const f = await abrir([sol(3, 'Solicitada')]);
    expect(el(f).textContent).toContain('Solicitud pendiente');
    expect(el(f).querySelector('button[name="enviar"]')).toBeNull();
    q(f, 'button[name="cancelar"]').click();
    http.expectOne(`${URL}/3/cancelar`).flush(sol(3, 'Cancelada'));
    await tick(f);
    http.expectOne(URL).flush([sol(3, 'Cancelada')]);
    await tick(f);
  });

  it('Muestra_una_raya_cuando_no_hay_motivo', async () => {
    const f = await abrir([sol(5, 'Aprobada')]);
    const motivo = Array.from(el(f).querySelectorAll('tbody td')).map(td => td.textContent?.trim());
    // El em-dash se renderiza como glifo real, no como la entidad literal "&mdash;".
    expect(motivo).toContain(String.fromCharCode(0x2014));
    expect(motivo).not.toContain('&mdash;');
  });

  it('Muestra_mensaje_ante_409_al_solicitar', async () => {
    const f = await abrir();
    poner(f, '#nombre', 'Anita');
    await f.whenStable();
    q(f, 'button[name="enviar"]').click();
    http.expectOne(URL).flush({ error: 'Ya tiene una solicitud de actualizaci\u00f3n pendiente.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Ya tiene una solicitud');
  });

  it('Sin_persona_409_al_cargar', async () => {
    const f = TestBed.createComponent(MisDatosComponent);
    await f.whenStable();
    http.expectOne(URL).flush({ error: 'x' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('no est\u00e1 ligado');
  });
});
