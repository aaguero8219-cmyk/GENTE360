import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ManualPuestosContenedorComponent } from './manual-puestos-contenedor.component';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

describe('ManualPuestosContenedor', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { localStorage.clear(); });

  it('Dibuja_4_pestanas_con_3_deshabilitadas_y_pide_elegir_clase', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos: [] }));
    const f = TestBed.createComponent(ManualPuestosContenedorComponent);
    await f.whenStable();
    http.expectOne(`${environment.apiBase}/catalogos/clases-puesto`).flush([
      { id: 7, codigo: 'PROF2', nombre: 'Profesional 2', activo: true },
    ]);
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    const e = f.nativeElement as HTMLElement;
    const tabs = [...e.querySelectorAll<HTMLButtonElement>('[role="tab"]')];
    expect(tabs.length).toBe(5);
    expect(tabs.filter((t) => t.disabled).length).toBe(3);
    expect(tabs[0].textContent).toContain('Estructura de la clase');
    expect(e.textContent).toContain('PROF2');
  });
});
