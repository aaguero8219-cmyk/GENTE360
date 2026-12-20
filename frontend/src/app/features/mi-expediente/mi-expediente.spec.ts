import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { MiExpedienteComponent } from './mi-expediente';
import { AutoservicioApi } from '@core/api/autoservicio.api';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

const persona = {
  id: 7, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-0234-0567', nombre: 'Ana', primerApellido: 'Mora',
  segundoApellido: 'Rojas', correo: 'ana@ifam.go.cr', telefono: '2222-0000', direccion: 'San Jose', estado: 'Activo',
  fechaIngreso: '2020-03-01', fechaBaseAntiguedad: '2020-03-01', contactosEmergencia: [], beneficiarios: [],
};
const nombramientos = [{
  id: 1, personaId: 7, puesto: 'Analista TI', clase: 'Profesional 2', jornada: 'Completa', condicion: 'Propiedad',
  vigenciaDesde: '2020-03-01', vigenciaHasta: null,
}];
const antiguedad = { personaId: 7, fechaBase: '2020-03-01', fechaCorte: '2026-12-01', anios: 6, meses: 9, semanas: 0, dias: 0, diasTotales: 2465, diasNoComputables: 0 };
const base = { personaId: 7, creadoPor: null, enRevisionPor: null, verificadoPor: null, fechaVerificacion: null };
const atestados = {
  grados: [], certificaciones: [], capacitaciones: [], experiencias: [],
  idiomas: [
    { ...base, id: 5, tipo: 'idioma', nombre: 'Ingles', nivel: 'B2', estadoVerificacion: 'RequiereSubsanacion', observacion: 'Falta constancia' },
    { ...base, id: 6, tipo: 'idioma', nombre: 'Frances', nivel: 'A1', estadoVerificacion: 'Verificado', observacion: null },
  ],
};
const ingreso = {
  checklist: [{ tipo: 'antecedentes', estado: 'vigente' }, { tipo: 'cedula', estado: 'pendiente' }],
  items: [{ id: 21, tipo: 'antecedentes', fechaEmision: '2026-01-10', fechaVencimiento: '2027-01-10', vencido: false, documentoId: 9, observacion: null, estado: 'vigente', fechaRegistro: '2026-01-11T10:00:00Z', motivoAnulacion: null, fechaAnulacion: null }],
};
const documentos = [{ id: 11, personaId: 7, nombre: 'Titulo.pdf', tamanoBytes: 2048, confidencialidad: 'Normal', fecha: '2026-05-01T10:00:00Z' }];

describe('MiExpediente', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

  async function abrir() {
    const f = TestBed.createComponent(MiExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/persona`).flush(persona);
    http.expectOne(`${api}/me/nombramientos`).flush(nombramientos);
    http.expectOne(r => r.url === `${api}/me/antiguedad`).flush(antiguedad);
    http.expectOne(`${api}/me/atestados`).flush(atestados);
    http.expectOne(`${api}/me/documentos`).flush(documentos);
    http.expectOne(`${api}/me/discapacidad`).flush(null, { status: 404, statusText: 'Not Found' });
    http.expectOne(`${api}/me/documentos-ingreso`).flush(ingreso);
    await tick(f);
    f.detectChanges();
    return f;
  }
  function poner(host: HTMLElement, id: string, v: string) {
    const i = host.querySelector<HTMLInputElement | HTMLSelectElement>('#' + id)!;
    i.value = v;
    i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input'));
  }
  const boton = (host: HTMLElement, name: string) => host.querySelector<HTMLButtonElement>(`button[name="${name}"]`)!;
  const catalogos = (): TestRequest[] => [
    http.expectOne(`${api}/catalogos/niveles-academicos`), http.expectOne(`${api}/catalogos/instituciones-educativas`), http.expectOne(`${api}/catalogos/paises`),
  ];

  it('Muestra_identidad_y_guarda_el_contacto', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('Ana Mora Rojas');
    expect(el(f).textContent).toContain('1-0234-0567');
    expect(el(f).querySelector<HTMLInputElement>('#c-correo')!.value).toBe('ana@ifam.go.cr');
    expect(el(f).querySelector<HTMLInputElement>('#c-telefono')!.value).toBe('2222-0000');

    poner(el(f), 'c-telefono', '8888-1111');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form[name="contacto"]')!.dispatchEvent(new Event('submit'));
    const put = http.expectOne(`${api}/me/persona/contacto`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ correo: 'ana@ifam.go.cr', telefono: '8888-1111', direccion: 'San Jose' });
    put.flush({ ...persona, telefono: '8888-1111' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Contacto actualizado');
  });

  it('Muestra_nombramientos_antiguedad_atestados_y_documentos', async () => {
    const f = await abrir();
    const t = el(f).textContent ?? '';
    expect(t).toContain('Analista TI');
    expect(t).toContain('6 a\u00f1os');
    expect(t).toContain('9 meses');
    expect(t).toContain('Ingles');
    expect(t).toContain('Requiere subsanaci\u00f3n');
    expect(t).toContain('Falta constancia');
    expect(t).toContain('Verificado');
    expect(t).toContain('Titulo.pdf');
  });

  it('Muestra_los_documentos_de_ingreso_solo_lectura_y_los_descarga', async () => {
    const f = await abrir();
    const t = el(f).textContent ?? '';
    expect(t).toContain('Mis documentos de ingreso');
    expect(el(f).querySelectorAll('[data-ingreso-check]').length).toBe(2);
    expect(el(f).querySelectorAll('tr[data-ingreso-fila]').length).toBe(1);
    expect(el(f).querySelector('button[name="registrar-ingreso"], button[name="anular-ingreso"]')).toBeNull();
    const espia = vi.spyOn(TestBed.inject(AutoservicioApi), 'descargarDocumentoIngreso').mockResolvedValue();
    boton(el(f), 'descargar-ingreso').click();
    expect(espia).toHaveBeenCalledWith(21, expect.any(String));
  });

  it('Descargar_un_documento_llama_a_descargarDocumento', async () => {
    const f = await abrir();
    const espia = vi.spyOn(TestBed.inject(AutoservicioApi), 'descargarDocumento').mockResolvedValue();
    boton(el(f), 'descargar').click();
    expect(espia).toHaveBeenCalledWith(11, 'Titulo.pdf');
  });

  it('El_alta_de_atestado_llama_a_registrarAtestado_y_recarga', async () => {
    const f = await abrir();
    boton(el(f), 'nuevo-atestado').click();
    await f.whenStable();
    f.detectChanges();
    catalogos().forEach(r => r.flush([]));
    await tick(f);
    poner(el(f), 'tipo', 'idiomas');
    await f.whenStable();
    poner(el(f), 'f-nombre', 'Portugues');
    poner(el(f), 'f-nivel', 'B1');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('g360-atestado-form form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/me/atestados/idiomas`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ nombre: 'Portugues', nivel: 'B1' });
    post.flush({ estadoVerificacion: 'Pendiente' });
    await tick(f);
    http.expectOne(`${api}/me/atestados`).flush(atestados);
    await tick(f);
  });

  it('En_subsanacion_ofrece_Editar_y_Reenviar_y_solo_ahi', async () => {
    const f = await abrir();
    expect(el(f).querySelectorAll('button[name="editar"]').length).toBe(1);
    expect(el(f).querySelectorAll('button[name="reenviar"]').length).toBe(1);

    boton(el(f), 'reenviar').click();
    const post = http.expectOne(`${api}/me/atestados/idiomas/5/reenviar`);
    expect(post.request.method).toBe('POST');
    post.flush(null);
    await tick(f);
    http.expectOne(`${api}/me/atestados`).flush(atestados);
    await tick(f);
  });

  it('Editar_un_atestado_en_subsanacion_llama_a_editarAtestado', async () => {
    const f = await abrir();
    boton(el(f), 'editar').click();
    await f.whenStable();
    f.detectChanges();
    catalogos().forEach(r => r.flush([]));
    await tick(f);
    poner(el(f), 'f-nivel', 'C1');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('g360-atestado-form form')!.dispatchEvent(new Event('submit'));
    const put = http.expectOne(`${api}/me/atestados/idiomas/5`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ nombre: 'Ingles', nivel: 'C1' });
    put.flush(null);
    await tick(f);
    http.expectOne(`${api}/me/atestados`).flush(atestados);
    await tick(f);
  });

  it('Avisa_si_el_usuario_no_esta_ligado_a_persona', async () => {
    const f = TestBed.createComponent(MiExpedienteComponent);
    await f.whenStable();
    const err = { error: 'x' };
    const c = { status: 409, statusText: 'Conflict' };
    http.expectOne(`${api}/me/persona`).flush(err, c);
    http.expectOne(`${api}/me/nombramientos`).flush(err, c);
    http.expectOne(r => r.url === `${api}/me/antiguedad`).flush(err, c);
    http.expectOne(`${api}/me/atestados`).flush(err, c);
    http.expectOne(`${api}/me/documentos`).flush(err, c);
    http.expectOne(`${api}/me/discapacidad`).flush(err, c);
    http.expectOne(`${api}/me/documentos-ingreso`).flush(err, c);
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('no est\u00e1 ligado a un funcionario');
    expect(el(f).querySelector('form')).toBeNull();
  });
});
