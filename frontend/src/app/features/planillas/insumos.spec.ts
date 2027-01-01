import { TestBed } from '@angular/core/testing';
import { Type } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SesionStore } from '@core/auth/sesion.store';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { environment } from '@env/environment';
import { PeriodosComponent } from './periodos';
import { PersonasPlanillaComponent } from './personas';
import { RevisionPlanillaComponent } from './revision';
import { MiPlanillaComponent, ibanCrValido } from './mi-planilla';
import { fechaCr } from './cifras';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const base = `${environment.apiBase}/planillas`;
const IBAN = 'CR05015202001026284066'; // ejemplo publico del registro de IBAN

describe('Insumos de planilla', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir<T>(c: Type<T>, url: string, respuesta: unknown, permisos = ['planilla.ver', 'planilla.calcular', 'planilla.configurar', 'planilla.revisar']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(c);
    await f.whenStable();
    http.expectOne(url).flush(respuesta as object);
    await esperar(f);
    return { f, el: f.nativeElement as HTMLElement };
  }

  it('valida_el_iban_y_muestra_fechas_sin_corrimiento', () => {
    expect(ibanCrValido(IBAN)).toBe(true);
    expect(ibanCrValido('cr05 0152 0200 1026 2840 66')).toBe(true);
    expect(ibanCrValido('CR06015202001026284066')).toBe(false);
    expect(ibanCrValido('CR05')).toBe(false);
    expect(fechaCr('2027-01-01')).toBe('01/01/2027');
    expect(fechaCr(null)).toBe('');
  });

  // ---- calendario
  const periodo = (id: number, anio: number, numero: number) => ({
    id, anio, numero, frecuencia: 'Mensual', desde: `${anio}-01-01`, hasta: `${anio}-01-31`, corteNovedades: `${anio}-01-20`, fechaAdelanto: null as string | null, fechaPago: `${anio}-01-29`, estado: 'Abierto',
  });

  it('calendario_genera_el_anio_siguiente_y_muestra_el_resultado', async () => {
    const { f, el } = await abrir(PeriodosComponent, `${base}/periodos`, [periodo(1, 2026, 1)]);
    expect(el.textContent).toContain('01/01/2026 al 31/01/2026');
    pulsar(el, 'Generar un a');
    await esperar(f);
    expect(el.querySelector('#pe-inicio')).toBeNull(); // ya hay calendario: continua solo
    llenar(el, 'pe-corte', 'x');
    pulsar(el, 'Generar periodos');
    http.expectNone(`${base}/periodos/generar`);
    llenar(el, 'pe-corte', '3');
    pulsar(el, 'Generar periodos');
    const r = http.expectOne(`${base}/periodos/generar`);
    expect(r.request.body).toEqual({ anio: 2027, inicio: null, diasPagoAntes: 0, diasCorteAntes: 3 });
    r.flush([periodo(2, 2027, 1)]);
    await esperar(f);
    http.expectOne(`${base}/periodos`).flush([periodo(1, 2026, 1), periodo(2, 2027, 1)]);
    await esperar(f);
    expect(el.textContent).toContain('01/01/2027 al 31/01/2027');
  });

  it('calendario_en_consulta_no_ofrece_cambios', async () => {
    const { el } = await abrir(PeriodosComponent, `${base}/periodos`, [periodo(1, 2026, 1)], ['planilla.ver']);
    expect(botones(el).length).toBe(0);
  });

  it('calendario_con_adelanto_permite_ajustar_las_tres_fechas', async () => {
    const { f, el } = await abrir(PeriodosComponent, `${base}/periodos`, [{ ...periodo(1, 2027, 1), fechaAdelanto: '2027-01-15' }]);
    expect(el.textContent).toContain('15/01/2027');
    pulsar(el, 'Ajustar');
    await esperar(f);
    expect(el.querySelectorAll('input[type=date]').length).toBe(3);
    pulsar(el, 'Guardar');
    const r = http.expectOne(`${base}/periodos/1`);
    expect(r.request.body).toEqual({ corteNovedades: '2027-01-20', fechaPago: '2027-01-29', fechaAdelanto: '2027-01-15' });
    r.flush({});
    await esperar(f);
    http.expectOne(`${base}/periodos`).flush([periodo(1, 2027, 1)]);
    await esperar(f);
  });

  // ---- personas
  const fila = { id: 5, nombre: 'Ana Mora', identificacion: '1-1', esquema: null, tieneCuenta: false, creditos: 0, pendientes: 0 };
  const detalle = { id: 5, nombre: 'Ana Mora', identificacion: '1-1', puesto: 'Analista', plaza: '10', esquemaSugerido: 'Global', perfiles: [] as object[], cuentas: [], creditos: [] };

  it('personas_propone_el_esquema_sugerido_y_no_ofrece_otro_mientras_este_pendiente', async () => {
    const lista = `${base}/personas?q=&pagina=1`;
    const { f, el } = await abrir(PersonasPlanillaComponent, lista, { total: 1, pagina: 1, personas: [fila] });
    expect(el.textContent).toContain('Sin definir');
    pulsar(el, 'Ver');
    http.expectOne(`${base}/personas/5`).flush(detalle);
    await esperar(f);
    http.expectOne(`${base}/personas/5/componentes`).flush([]);
    await esperar(f);
    expect((el.querySelector('#pp-esquema') as HTMLSelectElement).value).toBe('Global');
    pulsar(el, 'Proponer esquema');
    http.expectNone(`${base}/personas/5/perfiles`);
    llenar(el, 'pp-respaldo', 'Resoluci\u00f3n 1');
    llenar(el, 'pp-desde', '2027-01-01');
    pulsar(el, 'Proponer esquema');
    const r = http.expectOne(`${base}/personas/5/perfiles`);
    expect(r.request.body).toEqual({ esquema: 'Global', respaldo: 'Resoluci\u00f3n 1', vigenteDesde: '2027-01-01' });
    r.flush({}, { status: 201, statusText: 'Created' });
    await esperar(f);
    http.expectOne(`${base}/personas/5`).flush({ ...detalle, perfiles: [{ id: 1, esquema: 'Global', respaldo: 'R', vigenteDesde: '2027-01-01', vigenteHasta: null, estado: 'Propuesto', motivoRechazo: null }] });
    http.expectOne(lista).flush({ total: 1, pagina: 1, personas: [{ ...fila, pendientes: 1 }] });
    await esperar(f);
    http.expectOne(`${base}/personas/5/componentes`).flush([]);
    await esperar(f);
    expect(el.querySelector('#pp-esquema')).toBeNull();
    expect(el.querySelector('[role="status"]')?.textContent).toContain('Otra persona debe aprobarlo');
  });

  it('personas_muestra_el_perfil_anulado_con_su_motivo_y_permite_proponer_otro', async () => {
    const lista = `${base}/personas?q=&pagina=1`;
    const { f, el } = await abrir(PersonasPlanillaComponent, lista, { total: 1, pagina: 1, personas: [fila] });
    pulsar(el, 'Ver');
    http.expectOne(`${base}/personas/5`).flush({ ...detalle, perfiles: [{ id: 3, esquema: 'Global', respaldo: 'R', vigenteDesde: '2027-07-01', vigenteHasta: null,
      estado: 'Anulado', propuestoPor: 9, propuestoEn: '2027-07-01T10:00:00Z', motivoRechazo: null, motivoAnulacion: 'Reversi\u00f3n del traslado (AP-7)' }] });
    await esperar(f);
    http.expectOne(`${base}/personas/5/componentes`).flush([]);
    await esperar(f);
    expect(el.textContent).toContain('Anulado, no rige');
    expect(el.textContent).toContain('Reversi\u00f3n del traslado (AP-7)');
    expect(el.querySelector('#pp-esquema')).not.toBeNull();
  });

  const plusListo = { id: 9, codigo: 'PLUS-A', descripcion: 'Dedicaci\u00f3n', tipo: 'Cantidad', activo: true, columnas: [], concepto: null, estadoPago: 'Listo' };
  const componente = { id: 21, plusId: 9, codigoPlus: 'PLUS-A', tipoPlus: 'Cantidad', cantidad: '2.00', monto: null, respaldo: 'Oficio 5', vigenteDesde: '2027-01-01',
    vigenteHasta: null as string | null, estado: 'Aprobado', propuestoPor: 9, propuestoEn: '2026-12-29T10:00:00.123456Z', motivoRechazo: null };

  async function abrirPersona(componentes: object[]) {
    const lista = `${base}/personas?q=&pagina=1`;
    const r = await abrir(PersonasPlanillaComponent, lista, { total: 1, pagina: 1, personas: [fila] });
    pulsar(r.el, 'Ver');
    http.expectOne(`${base}/personas/5`).flush(detalle);
    await esperar(r.f);
    http.expectOne(`${base}/personas/5/componentes`).flush(componentes);
    await esperar(r.f);
    return { ...r, lista };
  }

  it('personas_lista_los_pluses_y_propone_uno', async () => {
    const { f, el, lista } = await abrirPersona([componente]);
    expect(el.textContent).toContain('Pluses reconocidos');
    expect(el.textContent).toContain('PLUS-A');
    pulsar(el, 'Proponer plus');
    http.expectOne(`${base}/pluses`).flush([plusListo, { ...plusListo, id: 10, codigo: 'PLUS-B', estadoPago: 'SinConcepto' }, { ...plusListo, id: 11, codigo: 'PLUS-P', tipo: 'Puntos' }]);
    await esperar(f);
    expect(el.querySelectorAll('#co-plus option').length).toBe(2); // el vacio y el unico plus listo
    pulsar(el, 'Guardar plus');
    await esperar(f);
    http.expectNone(`${base}/personas/5/componentes`);
    expect(el.querySelector('#co-plus')!.getAttribute('aria-invalid')).toBe('true');
    llenar(el, 'co-plus', '9');
    llenar(el, 'co-cantidad', '3.555');
    llenar(el, 'co-desde', '2027-02-01');
    llenar(el, 'co-respaldo', 'Oficio 7');
    pulsar(el, 'Guardar plus');
    await esperar(f);
    http.expectNone(`${base}/personas/5/componentes`);
    expect(el.querySelector('#co-cantidad')!.getAttribute('aria-describedby')).toBe('co-cantidad-err');
    llenar(el, 'co-cantidad', '3');
    pulsar(el, 'Guardar plus');
    const r = http.expectOne(`${base}/personas/5/componentes`);
    expect(r.request.body).toEqual({ plusId: 9, cantidad: '3', monto: null, respaldo: 'Oficio 7', vigenteDesde: '2027-02-01' });
    r.flush({}, { status: 201, statusText: 'Created' });
    await esperar(f);
    http.expectOne(`${base}/personas/5/componentes`).flush([componente, { ...componente, id: 22, estado: 'Propuesto', vigenteDesde: '2027-02-01' }]);
    http.expectOne(lista).flush({ total: 1, pagina: 1, personas: [{ ...fila, pendientes: 1 }] });
    await esperar(f);
    expect(el.querySelector('[role="status"]')?.textContent).toContain('Otra persona debe aprobarlo');
    expect(el.textContent).toContain('Propuesto, por aprobar');
    expect(el.querySelector('#co-plus')).toBeNull();
  });

  it('personas_cierra_un_plus_aprobado_y_abierto', async () => {
    const { f, el } = await abrirPersona([componente, { ...componente, id: 22, estado: 'Propuesto' }, { ...componente, id: 23, vigenteHasta: '2027-03-01' }]);
    const cerrar = botones(el).filter((b) => (b.getAttribute('aria-label') ?? '').startsWith('Cerrar plus'));
    expect(cerrar.length).toBe(1); // solo el aprobado con vigencia abierta
    cerrar[0].click();
    await esperar(f);
    pulsar(el, 'Confirmar cierre');
    await esperar(f);
    http.expectNone(`${base}/componentes/21/cerrar`);
    llenar(el, 'co-hasta', '2027-06-01');
    pulsar(el, 'Confirmar cierre');
    const r = http.expectOne(`${base}/componentes/21/cerrar`);
    expect(r.request.body).toEqual({ hasta: '2027-06-01' });
    r.flush({});
    await esperar(f);
    http.expectOne(`${base}/personas/5/componentes`).flush([{ ...componente, vigenteHasta: '2027-06-01' }]);
    await esperar(f);
    expect(el.textContent).toContain('hasta antes del 01/06/2027');
  });

  it('personas_en_consulta_no_ofrece_proponer_ni_cerrar_pluses', async () => {
    const lista = `${base}/personas?q=&pagina=1`;
    const { f, el } = await abrir(PersonasPlanillaComponent, lista, { total: 1, pagina: 1, personas: [fila] }, ['planilla.ver']);
    pulsar(el, 'Ver');
    http.expectOne(`${base}/personas/5`).flush(detalle);
    await esperar(f);
    http.expectOne(`${base}/personas/5/componentes`).flush([componente]);
    await esperar(f);
    expect(el.textContent).toContain('PLUS-A');
    expect(botones(el).some((b) => (b.textContent ?? '').includes('Proponer plus') || (b.getAttribute('aria-label') ?? '').startsWith('Cerrar plus'))).toBe(false);
  });

  it('personas_descarta_los_pluses_de_una_persona_que_ya_no_esta_abierta', async () => {
    const lista = `${base}/personas?q=&pagina=1`;
    const { f, el } = await abrir(PersonasPlanillaComponent, lista, { total: 2, pagina: 1, personas: [fila, { ...fila, id: 6, nombre: 'Beto Alfaro' }] });
    botones(el).filter((b) => b.textContent?.includes('Ver'))[0].click();
    http.expectOne(`${base}/personas/5`).flush(detalle);
    await esperar(f);
    botones(el).filter((b) => b.textContent?.includes('Ver'))[1].click();
    http.expectOne(`${base}/personas/6`).flush({ ...detalle, id: 6, nombre: 'Beto Alfaro' });
    await esperar(f);
    http.expectOne(`${base}/personas/6/componentes`).flush([{ ...componente, id: 31, codigoPlus: 'PLUS-B' }]);
    http.expectOne(`${base}/personas/5/componentes`).flush([componente]); // llega tarde
    await esperar(f);
    expect(el.textContent).toContain('PLUS-B');
    expect(el.textContent).not.toContain('PLUS-A');
  });

  // ---- revision
  const cuenta = { tipo: 'cuenta', id: 3, personaId: 5, persona: 'Ana Mora', detalle: 'Cuenta terminada en 4066', respaldo: 'Cert', vigenteDesde: '2026-12-28', propuestoEn: '2026-12-28T10:00:00.123456Z', impedimento: null as string | null, alertas: ['Otra persona ya usa esta misma cuenta.'] };

  it('revision_de_cuenta_pide_copiarla_del_documento', async () => {
    const { f, el } = await abrir(RevisionPlanillaComponent, `${base}/revision`, [cuenta, { ...cuenta, tipo: 'perfil', id: 4, detalle: 'Salario global', impedimento: 'La valida Rosa Solano, responsable de los cr\u00e9ditos fiscales.', alertas: [] }]);
    expect(el.textContent).toContain('La valida Rosa Solano');
    expect(el.textContent).toContain('misma cuenta');
    expect(botones(el).filter((b) => b.textContent?.includes('Aprobar')).length).toBe(1); // la propia no se ofrece
    pulsar(el, 'Aprobar');
    await esperar(f);
    pulsar(el, 'Confirmar cuenta');
    http.expectNone(`${base}/revision/cuenta/3/aprobar`);
    llenar(el, 'rv-texto', IBAN);
    pulsar(el, 'Confirmar cuenta');
    const r = http.expectOne(`${base}/revision/cuenta/3/aprobar`);
    expect(r.request.body).toEqual({ propuestoEn: cuenta.propuestoEn, iban: IBAN });
    r.flush(null);
    await esperar(f);
    http.expectOne(`${base}/revision`).flush([]);
    await esperar(f);
    expect(el.textContent).toContain('No hay solicitudes por revisar');
  });

  it('revision_de_componente_se_aprueba_directo', async () => {
    const plus = { ...cuenta, tipo: 'componente', id: 21, detalle: 'PLUS-A, cantidad 2.00', alertas: [] };
    const { f, el } = await abrir(RevisionPlanillaComponent, `${base}/revision`, [plus]);
    expect(el.textContent).toContain('Plus reconocido');
    pulsar(el, 'Aprobar');
    const r = http.expectOne(`${base}/revision/componente/21/aprobar`);
    expect(r.request.body).toEqual({ propuestoEn: plus.propuestoEn, iban: null });
    r.flush(null);
    await esperar(f);
    http.expectOne(`${base}/revision`).flush([]);
    await esperar(f);
    expect(el.textContent).toContain('Plus reconocido de Ana Mora: solicitud aprobada');
  });

  it('revision_de_componente_rechaza_con_motivo', async () => {
    const plus = { ...cuenta, tipo: 'componente', id: 21, detalle: 'PLUS-A', alertas: [] };
    const { f, el } = await abrir(RevisionPlanillaComponent, `${base}/revision`, [plus]);
    pulsar(el, 'Rechazar');
    await esperar(f);
    llenar(el, 'rv-texto', 'Falta el oficio');
    pulsar(el, 'Confirmar rechazo');
    const r = http.expectOne(`${base}/revision/componente/21/rechazar`);
    expect(r.request.body).toEqual({ propuestoEn: plus.propuestoEn, motivo: 'Falta el oficio' });
    r.flush(null);
    await esperar(f);
    http.expectOne(`${base}/revision`).flush([]);
    await esperar(f);
  });

  it('revision_de_credito_se_aprueba_directo_y_el_rechazo_exige_motivo', async () => {
    const credito = { ...cuenta, tipo: 'credito', id: 8, detalle: 'Hijo o hija: Luis', alertas: [] };
    const { f, el } = await abrir(RevisionPlanillaComponent, `${base}/revision`, [credito]);
    pulsar(el, 'Rechazar');
    await esperar(f);
    pulsar(el, 'Confirmar rechazo');
    http.expectNone(`${base}/revision/credito/8/rechazar`);
    pulsar(el, 'Cancelar');
    await esperar(f);
    pulsar(el, 'Aprobar');
    http.expectOne(`${base}/revision/credito/8/aprobar`).flush({ mensaje: 'La solicitud ya fue resuelta.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('ya fue resuelta');
  });

  // ---- autoservicio
  const mia = { cuentaVigente: null, cuentaPendiente: null, cuentaRechazada: null, creditos: [], dependientes: [{ identificacion: '1-2', nombre: 'Luis', tipo: 'Hijo' }] };

  it('mi_planilla_registra_la_cuenta_y_no_la_vuelve_a_mostrar', async () => {
    const url = `${base}/mi-planilla`;
    const { f, el } = await abrir(MiPlanillaComponent, url, mia, []);
    llenar(el, 'mp-iban', 'CR99');
    llenar(el, 'mp-resp', 'Certificaci\u00f3n');
    pulsar(el, 'Registrar cuenta');
    http.expectNone(`${url}/cuenta`);
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('20 d');
    llenar(el, 'mp-iban', IBAN);
    pulsar(el, 'Registrar cuenta');
    const r = http.expectOne(`${url}/cuenta`);
    expect(r.request.body).toEqual({ iban: IBAN, respaldo: 'Certificaci\u00f3n' });
    r.flush({});
    await esperar(f);
    http.expectOne(url).flush({ ...mia, cuentaPendiente: { id: 1, ultimos4: '4066', respaldo: 'x', vigenteDesde: '2026-12-28', vigenteHasta: null, estado: 'Propuesto', motivoRechazo: null } });
    await esperar(f);
    expect((el.querySelector('#mp-iban') as HTMLInputElement).value).toBe('');
    expect(el.textContent).toContain('4066 espera revisi');
    expect(el.textContent).not.toContain('0152020010');
  });

  it('mi_planilla_solicita_el_credito_del_dependiente_elegido', async () => {
    const url = `${base}/mi-planilla`;
    const { f, el } = await abrir(MiPlanillaComponent, url, mia, []);
    llenar(el, 'mp-dep', '0');
    llenar(el, 'mp-resp-cr', 'Declaraci\u00f3n');
    llenar(el, 'mp-desde', '2027-01-01');
    pulsar(el, 'Solicitar cr');
    const r = http.expectOne(`${url}/creditos`);
    expect(r.request.body).toEqual({ tipo: 'Hijo', identificacion: '1-2', respaldo: 'Declaraci\u00f3n', vigenteDesde: '2027-01-01' });
    r.flush({});
    await esperar(f);
    http.expectOne(url).flush(mia);
    await esperar(f);
  });

  it('mi_planilla_sin_dependientes_explica_donde_registrarlos', async () => {
    const { el } = await abrir(MiPlanillaComponent, `${base}/mi-planilla`, { ...mia, dependientes: [] }, []);
    expect(el.querySelector('a[href="/mis-datos"]')).not.toBeNull();
    expect(el.querySelector('#mp-dep')).toBeNull();
  });

  it('mi_planilla_sin_vinculo_confirmado_explica_y_oculta_formularios', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos: [] }));
    const f = TestBed.createComponent(MiPlanillaComponent);
    await f.whenStable();
    http.expectOne(`${base}/mi-planilla`).flush({ error: 'vinculo_no_confirmado', mensaje: 'x' }, { status: 403, statusText: 'Forbidden' });
    await esperar(f);
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Su usuario a\u00fan no est\u00e1 confirmado para planilla; consulte a Recursos Humanos.');
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(el.querySelector('#mp-iban')).toBeNull();
    expect(el.querySelector('#mp-dep')).toBeNull();
    expect(el.querySelector('#mp-resp-cr')).toBeNull();
  });

  it('ninguna_pantalla_de_planilla_dice_pagar', async () => {
    const { f, el } = await abrirPersona([componente]);
    pulsar(el, 'Proponer plus');
    http.expectOne(`${base}/pluses`).flush([plusListo]);
    await esperar(f);
    expect(el.textContent).not.toMatch(/pagar/i);
  });
});
