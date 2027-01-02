import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EscalaAccionesComponent } from './escala-acciones';
import { SesionStore } from '@core/auth/sesion.store';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { environment } from '@env/environment';
import { botones, esperar, jwt, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/escalas/4/acciones`;

const accion = (accionId: number, persona: string, mas = {}) => ({
  accionId, personaId: accionId, persona, nombramientoId: accionId + 100, clase: 'AumentoEscala', resultado: 'Aumento',
  estadoAccion: 'PendienteEnviar', esquemaAnterior: 'Compuesto', esquemaNuevo: 'Compuesto', montoAnterior: '800000.00',
  montoNuevo: '840000.00', compuestoAnterior: null, compuestoProyectado: null, montoGlobalCategoria: null, rigeDesde: '2027-01-01',
  aplicadoEn: null, anuladoEn: null, motivo: null, ...mas,
});
const datos = (mas = {}) => ({
  escalaId: 4, numero: 2, generable: true,
  avance: { generadas: 2, pendientesEnviar: 1, enFirma: 1, pendientesAplicar: 0, aplicadas: 0, anuladas: 0 },
  acciones: [
    accion(1, 'Ana Mora'),
    accion(2, 'Luis Rojas', {
      resultado: 'AumentoConTraslado', estadoAccion: 'EnFirma', esquemaNuevo: 'Global', montoAnterior: '1000000.00',
      montoNuevo: '1050000.00', compuestoProyectado: '1040000.00', montoGlobalCategoria: '1050000.00',
    }),
  ],
  noGeneradas: [{ personaId: 3, persona: 'Eva Solano', nombramientoId: 7, motivo: 'sin_perfil_pago', mensaje: 'La persona no tiene perfil de pago vigente.' }],
  ...mas,
});

describe('Acciones de personal de la escala', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(permisos: string[]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(EscalaAccionesComponent);
    f.componentRef.setInput('escalaId', 4);
    await esperar(f);
    return { f, el: f.nativeElement as HTMLElement };
  }

  it('muestra_avance_lista_y_no_generadas', async () => {
    const { f, el } = await abrir(['planilla.ver']);
    http.expectOne(url).flush(datos());
    await esperar(f);
    const kpi = (k: string) => el.querySelector(`[data-kpi="${k}"] .kv`)!.textContent!.trim();
    expect([kpi('generadas'), kpi('pendientesEnviar'), kpi('enFirma'), kpi('pendientesAplicar'), kpi('aplicadas'), kpi('anuladas')])
      .toEqual(['2', '1', '1', '0', '0', '0']);
    const tabla = el.querySelector('#tabla-acciones-escala')!.textContent!;
    expect(tabla).toContain('Ana Mora');
    expect(tabla).toContain('Aumento por escala');
    expect(tabla).toContain('Pendiente de enviar');
    expect(tabla).toContain('Aumento con traslado a salario global');
    expect(tabla).toContain('\u20a11 050 000,00');
    expect(tabla).toContain('En firma');
    expect(tabla).not.toContain('AumentoConTraslado');
    const no = el.querySelector('#tabla-no-generadas')!.textContent!;
    expect(no).toContain('Eva Solano');
    expect(no).toContain('La persona no tiene perfil de pago vigente.');
  });

  it('una_accion_aprobada_con_el_aumento_revertido_se_ve_revertida_con_su_motivo', async () => {
    const { f, el } = await abrir(['planilla.ver']);
    http.expectOne(url).flush(datos({ acciones: [accion(1, 'Ana Mora', { estadoAccion: 'Aprobada', aplicadoEn: '2027-01-02T10:00:00Z',
      anuladoEn: '2027-02-01T10:00:00Z', motivoAnulacion: 'La persona no estaba en esta categor\u00eda salarial en la fecha de rige.' })] }));
    await esperar(f);
    const tabla = el.querySelector('#tabla-acciones-escala')!.textContent!;
    expect(tabla).toContain('revertida');
    expect(tabla).not.toContain('anulada');
    expect(tabla).toContain('La persona no estaba en esta categor\u00eda salarial en la fecha de rige.');
  });

  it('generar_exige_planilla_calcular_y_recarga', async () => {
    const solo = await abrir(['planilla.ver']);
    http.expectOne(url).flush(datos());
    await esperar(solo.f);
    expect(botones(solo.el).map((b) => b.textContent!.trim())).not.toContain('Generar acciones');
    solo.f.destroy();

    const noGenerable = await abrir(['planilla.ver', 'planilla.calcular']);
    http.expectOne(url).flush(datos({ generable: false }));
    await esperar(noGenerable.f);
    expect(botones(noGenerable.el).map((b) => b.textContent!.trim())).not.toContain('Generar acciones');
    noGenerable.f.destroy();

    const { f, el } = await abrir(['planilla.ver', 'planilla.calcular']);
    http.expectOne(url).flush(datos());
    await esperar(f);
    pulsar(el, 'Generar acciones');
    const r = http.expectOne(`${url}/generar`);
    expect(r.request.method).toBe('POST');
    r.flush({ generadas: 3, yaExistian: 2, noGeneradas: 1 });
    await esperar(f);
    http.expectOne(url).flush(datos());
    await esperar(f);
    expect(el.querySelector('[role="status"]')!.textContent).toContain('Se generaron 3 acciones.');
  });

  it('sin_planilla_calcular_explica_por_que_no_puede_generar', async () => {
    const { f, el } = await abrir(['planilla.ver']);
    http.expectOne(url).flush(datos());
    await esperar(f);
    expect(el.querySelector('[data-id="aviso-permiso-generar"]')!.textContent).toContain('c\u00e1lculo de planilla');
    f.destroy();
    const con = await abrir(['planilla.ver', 'planilla.calcular']);
    http.expectOne(url).flush(datos());
    await esperar(con.f);
    expect(con.el.querySelector('[data-id="aviso-permiso-generar"]')).toBeNull();
  });

  it('error_de_carga_ofrece_reintentar_y_limpia_el_error', async () => {
    const { f, el } = await abrir(['planilla.ver']);
    http.expectOne(url).flush({}, { status: 500, statusText: 'Server Error' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')).not.toBeNull();
    pulsar(el, 'Reintentar');
    http.expectOne(url).flush(datos());
    await esperar(f);
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(el.querySelector('#tabla-acciones-escala')!.textContent).toContain('Ana Mora');
  });

  it('si_falla_la_recarga_tras_generar_no_deja_el_exito_junto_al_error', async () => {
    const { f, el } = await abrir(['planilla.ver', 'planilla.calcular']);
    http.expectOne(url).flush(datos());
    await esperar(f);
    pulsar(el, 'Generar acciones');
    http.expectOne(`${url}/generar`).flush({ generadas: 3, yaExistian: 0, noGeneradas: 0 });
    await esperar(f);
    http.expectOne(url).flush({}, { status: 500, statusText: 'Server Error' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')).not.toBeNull();
    expect(el.querySelector('.n-ok')).toBeNull();
    expect(botones(el).map((b) => b.textContent!.trim())).toContain('Reintentar');
  });

  it('generar_con_personas_con_error_muestra_aviso_con_nombres_y_reintento', async () => {
    const { f, el } = await abrir(['planilla.ver', 'planilla.calcular']);
    http.expectOne(url).flush(datos());
    await esperar(f);
    expect(el.querySelector('[data-id="aviso-fallidas"]')).toBeNull();
    pulsar(el, 'Generar acciones');
    http.expectOne(`${url}/generar`).flush({
      generadas: 2, yaExistian: 0, noGeneradas: 2, fallidas: 2,
      personasFallidas: [
        { personaId: 8, persona: 'Rosa Vargas', nombramientoId: 18, motivo: 'error_al_generar', mensaje: 'x' },
        { personaId: 9, persona: 'Juan Brenes', nombramientoId: 19, motivo: 'error_al_generar', mensaje: 'x' },
      ],
    });
    await esperar(f);
    http.expectOne(url).flush(datos());
    await esperar(f);
    const aviso = el.querySelector('[data-id="aviso-fallidas"]')!;
    expect(aviso).not.toBeNull();
    expect(aviso.getAttribute('role')).toBe('alert');
    const texto = aviso.textContent!;
    expect(texto).toContain('2 personas');
    expect(texto).toContain('Rosa Vargas');
    expect(texto).toContain('Juan Brenes');
    expect(texto).toContain('Generar acciones');
    expect(texto).toContain('soporte');
    expect(el.querySelector('.n-ok')!.textContent).toContain('Se generaron 2 acciones.');

    // Un nuevo intento sin fallidas quita el aviso.
    pulsar(el, 'Generar acciones');
    http.expectOne(`${url}/generar`).flush({ generadas: 2, yaExistian: 0, noGeneradas: 0, fallidas: 0, personasFallidas: [] });
    await esperar(f);
    http.expectOne(url).flush(datos());
    await esperar(f);
    expect(el.querySelector('[data-id="aviso-fallidas"]')).toBeNull();
  });

  it('el_motivo_error_al_generar_se_explica_en_la_tabla_de_no_generadas', async () => {
    const { f, el } = await abrir(['planilla.ver']);
    http.expectOne(url).flush(datos({
      noGeneradas: [{ personaId: 8, persona: 'Rosa Vargas', nombramientoId: 18, motivo: 'error_al_generar', mensaje: '' }],
    }));
    await esperar(f);
    const no = el.querySelector('#tabla-no-generadas')!.textContent!;
    expect(no).toContain('Rosa Vargas');
    expect(no).toContain('No se pudo registrar la acci\u00f3n');
    expect(no).not.toContain('error_al_generar');
  });

  it('error_de_carga_se_muestra', async () => {
    const { f, el } = await abrir(['planilla.ver']);
    http.expectOne(url).flush({}, { status: 403, statusText: 'Forbidden' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('No tiene permiso');
  });
});
