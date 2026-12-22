import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { OrganigramaComponent } from './organigrama';
import { CatalogosApi } from '@core/api/catalogos.api';
import { OrganigramaApi } from '@core/api/organigrama.api';
import { PersonasApi } from '@core/api/personas.api';
import { Autorizacion } from '@core/auth/autorizacion';

const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };

describe('Organigrama (admin)', () => {
  const permiso = signal(true);
  const permisoCat = signal(true);
  let api: Record<string, ReturnType<typeof vi.fn>>;

  beforeEach(() => {
    permiso.set(true);
    permisoCat.set(true);
    api = {
      tiposUnidad: vi.fn(async () => [
        { id: 1, codigo: 'DIR', nombre: 'Direcci\u00f3n', nivelDefault: 1, orden: 1, activo: true },
      ]),
      crearTipo: vi.fn(async () => {}),
      actualizarTipo: vi.fn(async () => {}),
      desactivarTipo: vi.fn(async () => undefined),
      jefaturas: vi.fn(async () => []),
      asignarJefatura: vi.fn(async () => {}),
      cerrarJefatura: vi.fn(async () => undefined),
      delegaciones: vi.fn(async () => []),
      crearDelegacion: vi.fn(async () => {}),
      eliminarDelegacion: vi.fn(async () => undefined),
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: OrganigramaApi, useValue: api },
        { provide: CatalogosApi, useValue: { unidades: () => Promise.resolve([{ id: 10, codigo: 'TI', nombre: 'Tecnolog\u00eda', padreId: null, jefaturaPersonaId: null, activo: true }]) } },
        { provide: PersonasApi, useValue: { listar: () => Promise.resolve({ items: [{ id: 7, nombre: 'Ana', primerApellido: 'Mora' }], total: 1, pagina: 1, tamano: 100 }) } },
        { provide: Autorizacion, useValue: { tienePermiso: (p: string) => (permiso() && p === 'organigrama.gestionar') || (permisoCat() && p === 'catalogos.editar') } },
      ],
    });
  });

  async function abrir() {
    const f = TestBed.createComponent(OrganigramaComponent);
    await f.whenStable();
    await tick(f);
    f.detectChanges();
    return f;
  }
  const botones = (el: HTMLElement) => [...el.querySelectorAll('button')].map((b) => b.textContent?.trim() ?? '').join('|');
  const boton = (el: HTMLElement, texto: string) => [...el.querySelectorAll('button')].find((b) => b.textContent?.includes(texto))!;

  it('lista los tipos y permite el alta con permiso de gestion', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Direcci\u00f3n');
    expect(botones(el)).toContain('Nuevo tipo');

    boton(el, 'Nuevo tipo').click();
    await tick(f); f.detectChanges();
    const codigo = el.querySelector<HTMLInputElement>('#tipo-codigo')!;
    codigo.value = 'DEP'; codigo.dispatchEvent(new Event('input'));
    const nombre = el.querySelector<HTMLInputElement>('#tipo-nombre')!;
    nombre.value = 'Departamento'; nombre.dispatchEvent(new Event('input'));
    await tick(f); f.detectChanges();
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await tick(f);

    expect(api['crearTipo']).toHaveBeenCalledWith(expect.objectContaining({ codigo: 'DEP', nombre: 'Departamento' }));
  });

  it('asignar jefatura llama a la API con la fecha', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    boton(el, 'Jefaturas').click();
    await tick(f); f.detectChanges();
    const unidad = el.querySelector<HTMLSelectElement>('#jef-unidad')!;
    unidad.value = '10'; unidad.dispatchEvent(new Event('change'));
    await tick(f); f.detectChanges();
    const persona = el.querySelector<HTMLSelectElement>('#jef-persona')!;
    persona.value = '7'; persona.dispatchEvent(new Event('change'));
    const desde = el.querySelector<HTMLInputElement>('#jef-desde')!;
    desde.value = '2027-01-15'; desde.dispatchEvent(new Event('input'));
    await tick(f); f.detectChanges();
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await tick(f);

    expect(api['asignarJefatura']).toHaveBeenCalledWith(10, expect.objectContaining({ personaId: 7, desde: '2027-01-15' }));
  });

  it('sin permiso oculta las acciones de escritura', async () => {
    permiso.set(false);
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Direcci\u00f3n');
    const txt = botones(el);
    expect(txt).not.toContain('Nuevo tipo');
    expect(txt).not.toContain('Editar');
    expect(txt).not.toContain('Desactivar');
  });

  it('la pestana Unidades se gatea con catalogos.editar, no con organigrama.gestionar', async () => {
    permisoCat.set(false); // gestiona organigrama pero no catalogos
    let f = await abrir();
    let el = f.nativeElement as HTMLElement;
    boton(el, 'Unidades').click();
    await tick(f); f.detectChanges();
    expect(botones(el)).not.toContain('Guardar');
    f.destroy();

    permisoCat.set(true);
    f = await abrir();
    el = f.nativeElement as HTMLElement;
    boton(el, 'Unidades').click();
    await tick(f); f.detectChanges();
    expect(botones(el)).toContain('Guardar');
  });
});

describe('Organigrama (arbol, huecos, cadena)', () => {
  let api: Record<string, ReturnType<typeof vi.fn>>;

  const arbol = [{
    id: 1, codigo: 'DE', nombre: 'Direcci\u00f3n Ejecutiva', padreId: null, tipo: { codigo: 'DIR', nombre: 'Direcci\u00f3n' }, nivelJerarquico: 1,
    jefatura: { personaId: 7, nombre: 'Ana Mora' },
    hijos: [{ id: 2, codigo: 'TI', nombre: 'Tecnolog\u00eda', padreId: 1, tipo: null, nivelJerarquico: 2, jefatura: null, hijos: [] }],
  }];

  beforeEach(() => {
    api = {
      tiposUnidad: vi.fn(async () => []),
      arbol: vi.fn(async () => arbol),
      huecos: vi.fn(async () => [
        { unidadId: 2, codigo: 'TI', nombre: 'Tecnolog\u00eda', tipo: 'SinJefatura' },
        { unidadId: 3, codigo: 'RH', nombre: 'Recursos Humanos', tipo: 'SinTipo' },
      ]),
      cadenaAprobadores: vi.fn(async () => ({
        tramite: 'vacaciones', solicitanteId: 7, fecha: '2027-01-15', tieneHuecos: true,
        pasos: [
          { orden: 1, unidadId: 10, rol: 'Jefatura', personaTitularId: 7, personaEfectivaId: 8, esSuplente: true, nota: 'Delegaci\u00f3n por vacaciones' },
          { orden: 2, unidadId: null, rol: 'SinAprobador', personaTitularId: null, personaEfectivaId: null, esSuplente: false, nota: 'Unidad sin jefatura' },
        ],
      })),
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: OrganigramaApi, useValue: api },
        { provide: CatalogosApi, useValue: { unidades: () => Promise.resolve([{ id: 10, codigo: 'TI', nombre: 'Tecnolog\u00eda', padreId: null, activo: true }]) } },
        { provide: PersonasApi, useValue: { listar: () => Promise.resolve({ items: [{ id: 7, nombre: 'Ana', primerApellido: 'Mora' }, { id: 8, nombre: 'Luis', primerApellido: 'Soto' }], total: 2, pagina: 1, tamano: 100 }) } },
        { provide: Autorizacion, useValue: { tienePermiso: () => false } },
      ],
    });
  });

  async function abrirEn(pestana: string) {
    const f = TestBed.createComponent(OrganigramaComponent);
    await f.whenStable(); await tick(f); f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    [...el.querySelectorAll('button.tab')].find((b) => b.textContent?.trim() === pestana)!.dispatchEvent(new Event('click'));
    await tick(f); f.detectChanges();
    return { f, el };
  }

  it('el arbol muestra los nodos y marca la unidad sin jefatura', async () => {
    const { el } = await abrirEn('Organigrama');
    expect(el.textContent).toContain('Direcci\u00f3n Ejecutiva');
    expect(el.textContent).toContain('Ana Mora');
    expect(el.textContent).toContain('Tecnolog\u00eda');
    expect(el.textContent).toContain('Sin jefatura');
  });

  it('huecos lista SinJefatura y SinTipo', async () => {
    const { el } = await abrirEn('Huecos');
    expect(el.textContent).toContain('Recursos Humanos');
    expect(el.textContent).toContain('Sin jefatura');
    expect(el.textContent).toContain('Sin tipo');
  });

  it('huecos vacio muestra el estado "Sin huecos"', async () => {
    api['huecos'].mockResolvedValue([]);
    const { el } = await abrirEn('Huecos');
    expect(el.textContent).toContain('Sin huecos');
  });

  it('la cadena llama a la API y muestra huecos, suplente y paso sin aprobador', async () => {
    const { f, el } = await abrirEn('Cadena de aprobadores');
    const sol = el.querySelector<HTMLSelectElement>('#cad-solicitante')!;
    sol.value = '7'; sol.dispatchEvent(new Event('change'));
    await tick(f); f.detectChanges();
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await tick(f); f.detectChanges();

    expect(api['cadenaAprobadores']).toHaveBeenCalledWith('vacaciones', 7, undefined);
    expect(el.textContent).toContain('Cadena con huecos');
    expect(el.textContent).toContain('Suplente');
    expect(el.textContent).toContain('Luis Soto');
    expect(el.textContent).toContain('Sin aprobador');
  });

  it('al cambiar de pestana se descarta la cadena previa', async () => {
    const { f, el } = await abrirEn('Cadena de aprobadores');
    const sol = el.querySelector<HTMLSelectElement>('#cad-solicitante')!;
    sol.value = '7'; sol.dispatchEvent(new Event('change'));
    await tick(f); f.detectChanges();
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await tick(f); f.detectChanges();
    expect(el.textContent).toContain('Cadena con huecos');

    [...el.querySelectorAll('button.tab')].find((b) => b.textContent?.trim() === 'Huecos')!.dispatchEvent(new Event('click'));
    await tick(f); f.detectChanges();
    [...el.querySelectorAll('button.tab')].find((b) => b.textContent?.trim() === 'Cadena de aprobadores')!.dispatchEvent(new Event('click'));
    await tick(f); f.detectChanges();
    expect(el.textContent).not.toContain('Cadena con huecos');
  });
});
