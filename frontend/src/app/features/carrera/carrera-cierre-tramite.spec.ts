import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { environment } from '@env/environment';
import { Autorizacion } from '@core/auth/autorizacion';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { MisRespaldosComponent } from '@features/mi-expediente/mis-respaldos';
import { JornadasNombramientosComponent } from '@features/parametrizacion/jornadas/jornadas-nombramientos';
import { EstudioCarreraComponent } from './estudio-carrera.component';
import { MisSolicitudesCarreraComponent } from './mis-solicitudes.component';
import { RecursosBandejaComponent } from './recursos-bandeja.component';
import type { Estudio, FilaRecurso, MiSolicitud } from './carrera.service';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown>; detectChanges(): void }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); f.detectChanges(); };
const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
const boton = (f: { nativeElement: unknown }, name: string) => el(f).querySelector<HTMLButtonElement>(`button[name="${name}"]`);
function poner(f: { nativeElement: unknown }, sel: string, v: string) {
  const i = el(f).querySelector<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>(sel)!;
  i.value = v;
  i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input'));
}

describe('Cierre del tramite de carrera', () => {
  let http: HttpTestingController;
  function configurar(permisos: string[] = []) {
    TestBed.configureTestingModule({ providers: [provideRouter([]), proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting(),
      { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } }] });
    http = TestBed.inject(HttpTestingController);
  }
  afterEach(() => http.verify());

  const solicitud = (x: Partial<MiSolicitud>): MiSolicitud => ({ id: 3, numero: 'SC-000003', tipo: 'Ajuste', estado: 'Recibida', fechaRecibo: '2026-12-20T10:00:00-06:00',
    atestados: [{ tipo: 'Capacitacion', id: 10, nombre: 'Curso A', estadoVerificacion: 'Verificado' }], motivoDevolucion: null, plazoDevolucion: null, motivoDenegacion: null,
    plazoRecurso: null, recurso: null, puntosOtorgados: null, rige: null, ...x });

  async function misSolicitudes(...s: MiSolicitud[]) {
    configurar();
    const f = TestBed.createComponent(MisSolicitudesCarreraComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/carrera/solicitudes`).flush(s);
    await tick(f);
    return f;
  }

  it('devuelta_muestra_motivo_y_plazo_y_permite_reenviar', async () => {
    const f = await misSolicitudes(solicitud({ estado: 'Devuelta', motivoDevolucion: 'Adjunte el comprobante', plazoDevolucion: '2027-01-05' }));
    expect(el(f).textContent).toContain('Adjunte el comprobante');
    expect(el(f).textContent).toContain('05/01/2027');
    boton(f, 'reenviar-solicitud')!.click();
    http.expectOne(`${api}/carrera/solicitudes/3/reenviar`).flush({ id: 3, estado: 'Recibida', fechaRecibo: '2026-12-20T10:00:00-06:00', reciboConservado: true });
    await tick(f);
    http.expectOne(`${api}/me/carrera/solicitudes`).flush([solicitud({})]);
    await tick(f);
    expect(el(f).textContent).toContain('Conserva su fecha de recibo');
    expect(boton(f, 'reenviar-solicitud')).toBeNull();
  });

  it('denegada_ofrece_recurso_y_aprobada_muestra_los_puntos', async () => {
    const f = await misSolicitudes(solicitud({ estado: 'Denegada', motivoDenegacion: 'No es afin', plazoRecurso: '2027-01-05' }), solicitud({ id: 4, estado: 'Resuelta', puntosOtorgados: 3, rige: '2027-01-01' }));
    const enlace = el(f).querySelector<HTMLAnchorElement>('[data-solicitud="3"] a[href*="recurso"]')!;
    expect(enlace.getAttribute('href')).toContain('solicitud=3');
    expect(el(f).querySelector('[data-solicitud="4"]')!.textContent).toContain('3 puntos');
    expect(el(f).querySelector('[data-solicitud="4"] a[href*="recurso"]')).toBeNull();
  });

  const estudio = (origen: string): Estudio => ({ solicitudId: 3, numero: 'SC-000003', personaId: 7, estado: 'EnEstudio', origenRequisitos: origen, puedeAprobar: false, bloqueos: [], pendientes: [],
    items: [{ codigo: 'TituloRequisito', etiqueta: 'T', resultado: 'PorRevisar', legal: false, detalle: "Indique el requisito para comparar 'Curso A'.", atestadoTipo: 'Capacitacion', atestadoId: 10 },
      { codigo: 'Afinidad', etiqueta: 'Afinidad', resultado: 'PorRevisar', legal: false, detalle: 'Valore', atestadoTipo: 'Capacitacion', atestadoId: 10 }], experiencia: { puntos: 0, norma: 'x' }, calculo: null });

  async function abrirEstudio(origen: string, permisos: string[]) {
    configurar(permisos);
    const f = TestBed.createComponent(EstudioCarreraComponent);
    await f.whenStable();
    http.expectOne(`${api}/carrera/solicitudes/bandeja`).flush([{ id: 3, numero: 'SC-000003', personaId: 7, persona: 'Ana', unidadId: null, unidad: null, tipo: 'Ajuste', estado: 'Recibida', fechaRecibo: '2026-12-20T10:00:00-06:00' }]);
    await tick(f);
    boton(f, 'estudiar')!.click();
    http.expectOne(`${api}/carrera/solicitudes/3/estudio`).flush(estudio(origen));
    await tick(f);
    return f;
  }

  it('requisito_a_mano_exige_grado_y_fuente_y_se_envia_al_calcular', async () => {
    const f = await abrirEstudio('SinDefinir', ['carrera.gestionar']);
    poner(f, '#req-grado', 'Licenciatura');
    await tick(f);
    boton(f, 'calcular')!.click();
    await tick(f);
    http.expectNone(`${api}/carrera/solicitudes/3/estudio/calcular`);
    expect(el(f).textContent).toContain('la fuente');
    expect(el(f).querySelector<HTMLSelectElement>('#req-grado')!.value).toBe('Licenciatura');
    poner(f, '#req-fuente', 'Manual 2020');
    poner(f, 'select[name="afin-Capacitacion-10"]', 'false');
    poner(f, 'textarea[name="fundamento-Capacitacion-10"]', 'Otra materia');
    await tick(f);
    boton(f, 'calcular')!.click();
    const r = http.expectOne(`${api}/carrera/solicitudes/3/estudio/calcular`);
    expect(r.request.body).toEqual({ juicios: [{ tipo: 'Capacitacion', id: 10, afin: false, fundamento: 'Otra materia' }], requisitoAMano: { gradoRequerido: 'Licenciatura', capacitaciones: [], fuente: 'Manual 2020' } });
    r.flush(estudio('IndicadoAMano'));
    await tick(f);
  });

  it('con_manual_vigente_no_pide_requisito_y_quien_solo_resuelve_no_calcula_ni_devuelve', async () => {
    const f = await abrirEstudio('ManualVigente', ['carrera.resolver']);
    expect(el(f).querySelector('#req-grado')).toBeNull();
    expect(boton(f, 'calcular')).toBeNull();
    expect(boton(f, 'devolver')).toBeNull();
    expect(boton(f, 'aprobar-clave')).not.toBeNull();
  });

  it('devolver_reabre_los_atestados_marcados', async () => {
    const f = await abrirEstudio('ManualVigente', ['carrera.gestionar', 'atestados.verificar']);
    el(f).querySelector<HTMLInputElement>('input[name="reabrir-Capacitacion-10"]')!.click();
    poner(f, '#dev-motivo', 'Falta el comprobante');
    await tick(f);
    boton(f, 'devolver')!.click();
    http.expectOne(`${api}/carrera/solicitudes/3/devolver`).flush({ id: 3, estado: 'Devuelta', plazo: '2027-01-06' });
    await tick(f);
    const r = http.expectOne(`${api}/personas/7/atestados/capacitaciones/10/subsanacion`);
    expect(r.request.body).toEqual({ motivo: 'Falta el comprobante' });
    r.flush({});
    await tick(f);
    http.expectOne(`${api}/carrera/solicitudes/bandeja`).flush([]);
    await tick(f);
    expect(el(f).textContent).toContain('06/01/2027');
  });

  const recurso = (x: Partial<FilaRecurso>): FilaRecurso => ({ id: 9, solicitudId: 3, numero: 'SC-000003', personaId: 7, persona: 'Ana Mora', tipo: 'Revocatoria', fecha: '2027-01-02', plazo: '2027-01-05',
    extemporaneo: false, motivo: 'Es afin', motivoDenegacion: 'No es afin', resultado: null, fundamento: null, puedeResolver: true, impedimento: null, ...x });

  it('recursos_acoge_con_fundamento_y_no_ofrece_resolver_a_quien_no_puede', async () => {
    configurar(['carrera.resolver']);
    const f = TestBed.createComponent(RecursosBandejaComponent);
    await f.whenStable();
    http.expectOne(`${api}/carrera/recursos?estado=pendiente`).flush([recurso({}), recurso({ id: 10, puedeResolver: false, impedimento: 'Usted estudio la solicitud.' })]);
    await tick(f);
    expect(el(f).querySelector('[data-recurso="10"] button[name="resolver"]')).toBeNull();
    expect(el(f).querySelector('[data-recurso="10"]')!.textContent).toContain('Usted estudio');
    boton(f, 'resolver')!.click();
    await tick(f);
    expect(boton(f, 'acoger')!.disabled).toBe(true);
    poner(f, 'textarea[name="fundamento"]', 'Se demuestra la afinidad');
    await tick(f);
    boton(f, 'acoger')!.click();
    await tick(f);
    const r = http.expectOne(`${api}/carrera/recursos/9/resolver`);
    expect(r.request.body).toEqual({ resultado: 'Acogido', fundamento: 'Se demuestra la afinidad' });
    r.flush({ resultado: 'Acogido' });
    await tick(f);
    http.expectOne(`${api}/carrera/recursos?estado=pendiente`).flush([]);
    await tick(f);
  });

  it('recurso_extemporaneo_solo_permite_rechazar', async () => {
    configurar(['carrera.resolver']);
    const f = TestBed.createComponent(RecursosBandejaComponent);
    await f.whenStable();
    http.expectOne(`${api}/carrera/recursos?estado=pendiente`).flush([recurso({ extemporaneo: true })]);
    await tick(f);
    boton(f, 'resolver')!.click();
    await tick(f);
    expect(boton(f, 'acoger')).toBeNull();
    expect(boton(f, 'rechazar')).not.toBeNull();
  });

  it('respaldos_avisa_el_comprobante_faltante_y_lo_sube', async () => {
    configurar();
    const f = TestBed.createComponent(MisRespaldosComponent);
    f.componentRef.setInput('tipo', 'capacitacion');
    f.componentRef.setInput('atestadoId', 10);
    f.componentRef.setInput('editable', true);
    f.componentRef.setInput('pideComprobante', true);
    f.detectChanges();
    const url = `${api}/me/atestados/capacitaciones/10/documentos`;
    http.expectOne(url).flush([{ id: 1, nombre: 'cert.pdf', tamanoBytes: 5, fecha: '2026-12-01T00:00:00Z', clase: 'certificado' }]);
    await tick(f);
    expect(el(f).querySelector('[data-respaldo="comprobante"]')!.textContent).toContain('Falta adjuntar');
    expect(el(f).querySelector('[data-respaldo="certificado"]')!.textContent).not.toContain('Falta adjuntar');
    const campo = el(f).querySelector<HTMLInputElement>('#rs-comprobante-10')!;
    Object.defineProperty(campo, 'files', { value: { item: () => new File(['x'], 'pago.pdf') }, configurable: true });
    campo.dispatchEvent(new Event('change'));
    await tick(f);
    const r = http.expectOne((x) => x.method === 'POST' && x.url === url);
    expect((r.request.body as FormData).get('clase')).toBe('comprobante');
    r.flush({ id: 2 });
    await tick(f);
    http.expectOne(url).flush([]);
    await tick(f);
  });

  it('jornadas_sugiere_por_nombre_pero_solo_asigna_al_confirmar', async () => {
    configurar();
    const f = TestBed.createComponent(JornadasNombramientosComponent);
    await f.whenStable();
    http.expectOne(`${api}/nombramientos/sin-jornada`).flush([{ texto: 'tiempo completo', nombramientos: 4, plazas: 5 }]);
    http.expectOne(`${api}/nombramientos/jornadas`).flush([{ id: 1, codigo: 'TC', nombre: 'Tiempo Completo', proporcion: 1 }, { id: 2, codigo: 'X', nombre: 'Sin dato', proporcion: null }]);
    await tick(f);
    http.expectNone(`${api}/nombramientos/asignar-jornada`);
    expect(el(f).querySelector<HTMLSelectElement>('#jn-0')!.value).toBe('1');
    boton(f, 'asignar')!.click();
    const r = http.expectOne(`${api}/nombramientos/asignar-jornada`);
    expect(r.request.body).toEqual({ texto: 'tiempo completo', jornadaId: 1 });
    r.flush({ nombramientos: 4, plazas: 5 });
    await tick(f);
    http.expectOne(`${api}/nombramientos/sin-jornada`).flush([]);
    http.expectOne(`${api}/nombramientos/jornadas`).flush([]);
    await tick(f);
  });
});
