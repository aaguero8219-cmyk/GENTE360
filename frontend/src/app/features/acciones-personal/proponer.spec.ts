import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ProponerAccionComponent } from './proponer';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

function escribir(f: { nativeElement: unknown }, id: string, valor: string) {
  const c = el(f).querySelector<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>('#' + id)!;
  c.value = valor;
  c.dispatchEvent(new Event(c instanceof HTMLSelectElement ? 'change' : 'input'));
}

const vacante = {
  id: 12, numero: 'P-0012', clase: 'Profesional 2', jornada: 'Tiempo completo', unidadId: 3, condicion: 'Propiedad',
  categoriaSalarial: null, montoBase: null, partida: null, estado: 'Activa', ocupante: null,
};

describe('ProponerAccion con plaza destino', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('al elegir la plaza destino prellena y envia PlazaIdDestino', async () => {
    const f = TestBed.createComponent(ProponerAccionComponent);
    await f.whenStable();
    http.expectOne(`${api}/acciones-personal/tipos-accion`).flush([{ id: 7, nombre: 'Traslado', codigo: 'TRAS', clase: 'Traslado' }]);
    const v = http.expectOne(x => x.url.startsWith(`${api}/plazas`));
    expect(v.request.url).toContain('ocupacion=vacante');
    v.flush({ items: [vacante], total: 1 });
    await tick(f);
    f.detectChanges();

    escribir(f, 'ap-buscar', 'ana');
    await f.whenStable();
    el(f).querySelector<HTMLButtonElement>('button[name="buscar"]')!.click();
    http.expectOne(r => r.url.startsWith(`${api}/personas`))
      .flush({ items: [{ id: 5, nombre: 'Ana', primerApellido: 'Mora', numeroIdentificacion: 'x' }], total: 1, pagina: 1, tamano: 10 });
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="elegir"]')!.click();
    await tick(f);
    f.detectChanges();

    escribir(f, 'ap-plaza', '12');
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector<HTMLInputElement>('#ap-clase')!.value).toBe('Profesional 2');
    expect(el(f).querySelector<HTMLInputElement>('#ap-jornada')!.value).toBe('Tiempo completo');
    expect(el(f).querySelector<HTMLInputElement>('#ap-unidad')!.value).toBe('3');

    escribir(f, 'ap-tipo', '7');
    escribir(f, 'ap-puesto', 'Profesional 2');
    escribir(f, 'ap-cond', 'Interino');
    escribir(f, 'ap-fecha', '2027-01-15');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/acciones-personal`);
    expect(post.request.body).toEqual({
      personaId: 5, tipoAccionPersonalId: 7, puesto: 'Profesional 2', clase: 'Profesional 2', jornada: 'Tiempo completo',
      condicion: 'Interino', fechaEfectiva: '2027-01-15', unidadId: 3, plazaIdDestino: 12,
    });
    post.flush({ id: 1 });
    await tick(f);
  });
});
