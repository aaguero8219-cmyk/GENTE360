import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { InstitucionesComponent } from './instituciones';
import { environment } from '@env/environment';

const url = `${environment.apiBase}/plataforma/instituciones`;

describe('Instituciones (plataforma)', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function esperar(f: { whenStable(): Promise<unknown> }) {
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
  }

  async function abrir(existentes: unknown[] = []) {
    const f = TestBed.createComponent(InstitucionesComponent);
    await f.whenStable();
    http.expectOne(url).flush(existentes);
    await esperar(f);
    return f;
  }

  function llenar(el: HTMLElement, id: string, v: string) {
    const i = el.querySelector<HTMLInputElement>('#' + id)!;
    i.value = v;
    i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
  }

  const crear = (el: HTMLElement) => [...el.querySelectorAll('button')].find((b) => b.textContent?.includes('Crear'))!.click();

  it('Alta_institucion_muestra_codigo_generado', async () => {
    const f = await abrir([{ id: 1, codigo: 'ifam', nombre: 'IFAM', tipo: 'Publico', paqueteNormativo: 'cr-sector-publico' }]);
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('ifam');
    llenar(el, 'inst-nombre', 'Corporaci\u00f3n XYZ');
    llenar(el, 'inst-tipo', 'Privado');
    llenar(el, 'inst-paquete', 'cr-sector-privado');
    crear(el);
    const r = http.expectOne(url);
    expect(r.request.method).toBe('POST');
    expect(r.request.body.nombre).toBe('Corporaci\u00f3n XYZ');
    expect(r.request.body.tipo).toBe('Privado');
    expect(r.request.body.paqueteNormativo).toBe('cr-sector-privado');
    expect('codigo' in r.request.body).toBe(false);
    r.flush({ id: 2, codigo: 'corporacion-xyz', nombre: 'Corporaci\u00f3n XYZ', tipo: 'Privado', paqueteNormativo: r.request.body.paqueteNormativo });
    await esperar(f);
    expect(el.querySelector('[role="status"]')!.textContent).toContain('corporacion-xyz');
    // se recarga el listado
    http.expectOne(url).flush([{ id: 2, codigo: 'corporacion-xyz', nombre: 'Corporaci\u00f3n XYZ', tipo: 'Privado', paqueteNormativo: 'x' }]);
    await esperar(f);
  });

  it('Codigo_duplicado_409_muestra_el_mensaje', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'inst-nombre', 'IFAM');
    llenar(el, 'inst-codigo', 'ifam');
    llenar(el, 'inst-paquete', 'cr-sector-publico');
    crear(el);
    const r = http.expectOne(url);
    expect(r.request.body.codigo).toBe('ifam');
    r.flush({ error: 'Ya existe una instituci\u00f3n con ese c\u00f3digo.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('Ya existe una instituci\u00f3n con ese c\u00f3digo.');
  });

  it('Formato_de_codigo_400_muestra_el_mensaje', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'inst-nombre', 'XYZ');
    llenar(el, 'inst-codigo', 'Mal Codigo!');
    llenar(el, 'inst-paquete', 'cr-servicio-civil');
    crear(el);
    http.expectOne(url).flush(
      { errors: { codigo: ['El c\u00f3digo debe tener 2 a 40 caracteres: min\u00fasculas, d\u00edgitos y guiones.'] } },
      { status: 400, statusText: 'Bad Request' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('min\u00fasculas');
  });

  it('Sin_paquete_normativo_no_llama_al_api', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'inst-nombre', 'XYZ');
    crear(el);
    http.expectNone(url);
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('paquete');
  });

  it('Nombre_vacio_no_llama_al_api', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    crear(el);
    http.expectNone(url);
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('nombre');
  });

  describe('modulo de planillas', () => {
    const ifam = { id: 4, codigo: 'ifam', nombre: 'IFAM', tipo: 'Publico', paqueteNormativo: 'cr-sector-publico', modulosJson: '["expediente"]' };
    const btn = (el: HTMLElement, etiqueta: string) =>
      [...el.querySelectorAll('button')].find((b) => b.getAttribute('aria-label') === etiqueta || b.textContent?.includes(etiqueta))!;

    it('muestra_el_estado_del_modulo_en_texto', async () => {
      const f = await abrir([ifam, { ...ifam, id: 5, codigo: 'muni', nombre: 'Muni', modulosJson: '["planillas"]' }]);
      const t = (f.nativeElement as HTMLElement).textContent ?? '';
      expect(t).toContain('Planillas inactivo');
      expect(t).toContain('Planillas activo');
    });

    it('activar_envia_las_dos_custodias', async () => {
      const f = await abrir([ifam]);
      const el = f.nativeElement as HTMLElement;
      btn(el, 'Gestionar planillas de IFAM').click();
      await esperar(f);
      llenar(el, 'pl-custodio-1', 'ana@ifam.go.cr');
      llenar(el, 'pl-custodio-2', 'luis@ifam.go.cr');
      btn(el, 'Activar planillas').click();
      const r = http.expectOne(`${url}/4/modulos/planillas`);
      expect(r.request.method).toBe('PUT');
      expect(r.request.body).toEqual({ activo: true, custodios: ['ana@ifam.go.cr', 'luis@ifam.go.cr'] });
      r.flush({ activo: true, modulosJson: '["expediente","planillas"]' });
      await esperar(f);
      http.expectOne(url).flush([{ ...ifam, modulosJson: '["expediente","planillas"]' }]);
      await esperar(f);
      expect(el.textContent).toContain('Planillas activo');
    });

    it('un_422_muestra_el_motivo_junto_al_correo_que_fallo', async () => {
      const f = await abrir([ifam]);
      const el = f.nativeElement as HTMLElement;
      btn(el, 'Gestionar planillas de IFAM').click();
      await esperar(f);
      llenar(el, 'pl-custodio-1', 'ana@ifam.go.cr');
      llenar(el, 'pl-custodio-2', 'luis@ifam.go.cr');
      btn(el, 'Activar planillas').click();
      http.expectOne(`${url}/4/modulos/planillas`).flush(
        { correo: 'luis@ifam.go.cr', motivo: 'El usuario no existe o no est\u00e1 activo en la instituci\u00f3n.' },
        { status: 422, statusText: 'Unprocessable Entity' });
      await esperar(f);
      const segundo = el.querySelector<HTMLInputElement>('#pl-custodio-2')!;
      expect(segundo.getAttribute('aria-invalid')).toBe('true');
      expect(el.querySelector('#' + segundo.getAttribute('aria-describedby'))!.textContent).toContain('no existe o no est\u00e1 activo');
      expect(el.querySelector<HTMLInputElement>('#pl-custodio-1')!.getAttribute('aria-invalid')).not.toBe('true');
      expect(segundo.value).toBe('luis@ifam.go.cr');
    });

    it('un_422_con_un_correo_que_no_coincide_se_muestra_como_error_general', async () => {
      const f = await abrir([ifam]);
      const el = f.nativeElement as HTMLElement;
      btn(el, 'Gestionar planillas de IFAM').click();
      await esperar(f);
      llenar(el, 'pl-custodio-1', 'ana@ifam.go.cr');
      llenar(el, 'pl-custodio-2', 'luis@ifam.go.cr');
      btn(el, 'Activar planillas').click();
      http.expectOne(`${url}/4/modulos/planillas`).flush(
        { correo: 'otra@ifam.go.cr', motivo: 'La persona ya no cumple la aptitud de custodia.' },
        { status: 422, statusText: 'Unprocessable Entity' });
      await esperar(f);
      expect(el.querySelector('[role="alert"]')!.textContent).toContain('ya no cumple la aptitud');
      for (const id of ['pl-custodio-1', 'pl-custodio-2']) {
        expect(el.querySelector<HTMLInputElement>('#' + id)!.getAttribute('aria-invalid')).not.toBe('true');
      }
    });

    it('activar_sin_dos_correos_distintos_no_llama_al_api', async () => {
      const f = await abrir([ifam]);
      const el = f.nativeElement as HTMLElement;
      btn(el, 'Gestionar planillas de IFAM').click();
      await esperar(f);
      llenar(el, 'pl-custodio-1', 'ana@ifam.go.cr');
      llenar(el, 'pl-custodio-2', 'ANA@ifam.go.cr');
      btn(el, 'Activar planillas').click();
      http.expectNone(`${url}/4/modulos/planillas`);
      await esperar(f);
      expect(el.querySelector('[role="alert"]')!.textContent).toContain('distintos');
    });

    it('desactivar_no_pide_custodias', async () => {
      const f = await abrir([{ ...ifam, modulosJson: '["planillas"]' }]);
      const el = f.nativeElement as HTMLElement;
      btn(el, 'Gestionar planillas de IFAM').click();
      await esperar(f);
      btn(el, 'Desactivar planillas').click();
      const r = http.expectOne(`${url}/4/modulos/planillas`);
      expect(r.request.body).toEqual({ activo: false, custodios: [] });
      r.flush({ activo: false, modulosJson: '[]' });
      await esperar(f);
      http.expectOne(url).flush([{ ...ifam, modulosJson: '[]' }]);
      await esperar(f);
    });
  });
});
