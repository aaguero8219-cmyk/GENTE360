import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ReclutamientoComponent } from './reclutamiento';
import { ReclutamientoApi } from '@core/api/reclutamiento.api';
import { Autorizacion } from '@core/auth/autorizacion';

const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };

const sel = { concurso: 'C-1', tipoConcurso: 'Externo', resultado: 'Seleccionado', estado: 'Pendiente', fechaCierre: '2026-12-01', motivo: null,
  plazaCodigo: 'P-9', cargo: 'Analista', identificacion: '1-1111-1111', nombreCandidato: 'Ana Mora', puntaje: 90, personaId: 7,
  recibido: '2026-12-02', procesado: null };

describe('Reclutamiento (bandeja)', () => {
  const admin = signal(true);
  const habilitado = signal(true);
  let api: Record<string, ReturnType<typeof vi.fn>>;

  beforeEach(() => {
    admin.set(true); habilitado.set(true);
    api = {
      estado: vi.fn(async () => ({ habilitado: habilitado(), ok: true, ambiente: 'qa' })),
      selecciones: vi.fn(async () => [sel]),
      detalle: vi.fn(async () => ({
        seleccion: sel, correo: 'ana@x.cr', telefono: '8888', documentos: [{ id: 1, nombre: 'cv.pdf', tipoDocumentalId: 1, tamanoBytes: 2048, descargaUrl: '/personas/7/documentos/1' }],
        nominaElegibles: [{ posicion: 2, puntaje: 85 }, { posicion: 3, puntaje: 80, nombre: 'Luis Noseleccionado' }],
      })),
      descargarDocumento: vi.fn(async () => {}),
      registrarIngreso: vi.fn(async () => ({ yaConfirmado: false, seleccion: { ...sel, estado: 'Nombrado' } })),
    };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: ReclutamientoApi, useValue: api },
        { provide: Autorizacion, useValue: { esAdminInstitucion: () => admin(), tienePermiso: () => true } },
      ],
    });
  });

  async function abrir() {
    const f = TestBed.createComponent(ReclutamientoComponent);
    await f.whenStable(); await tick(f); f.detectChanges();
    return f;
  }
  const texto = (f: { nativeElement: unknown }) => (f.nativeElement as HTMLElement).textContent ?? '';
  const boton = (el: HTMLElement, t: string) => [...el.querySelectorAll('button')].find((b) => b.textContent?.includes(t));

  it('lista las selecciones', async () => {
    const f = await abrir();
    expect(texto(f)).toContain('C-1');
    expect(texto(f)).toContain('Ana Mora');
  });

  it('el detalle muestra solo posicion y puntaje de los elegibles', async () => {
    const f = await abrir();
    boton(f.nativeElement, 'Ver detalle')!.click();
    await tick(f); f.detectChanges();
    const tabla = (f.nativeElement as HTMLElement).querySelector('[data-testid="elegibles"]')!;
    expect(tabla.textContent).toContain('85');
    expect(tabla.textContent).not.toContain('Ana');
    expect(tabla.querySelectorAll('th').length).toBe(2);
    expect(texto(f)).toContain('ana@x.cr');
    expect(texto(f)).not.toContain('Luis Noseleccionado');
    expect(texto(f)).not.toContain('Noseleccionado');
    const link = (f.nativeElement as HTMLElement).querySelector('a[href="/personas/7"]');
    expect(link?.textContent).toContain('Ir al expediente');
  });

  it('el administrador ve sincronizar catalogos; otro usuario no', async () => {
    let f = await abrir();
    expect(boton(f.nativeElement, 'Sincronizar cat')).toBeTruthy();
    TestBed.resetTestingModule();
    admin.set(false);
    TestBed.configureTestingModule({ providers: [
      provideRouter([]),
      { provide: ReclutamientoApi, useValue: api },
      { provide: Autorizacion, useValue: { esAdminInstitucion: () => admin() } },
    ] });
    f = await abrir();
    expect(boton(f.nativeElement, 'Sincronizar cat')).toBeUndefined();
  });

  it('integracion deshabilitada: no consulta selecciones ni muestra acciones', async () => {
    habilitado.set(false);
    const f = await abrir();
    expect(api['selecciones']).not.toHaveBeenCalled();
    expect(texto(f)).toContain('Deshabilitada');
    expect(boton(f.nativeElement, 'Sincronizar cat')).toBeUndefined();
  });
});
