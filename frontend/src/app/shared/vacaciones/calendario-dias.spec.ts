import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CalendarioDiasComponent } from './calendario-dias';
import { DiaAlta } from '@core/api/vacaciones.api';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

@Component({ imports: [CalendarioDiasComponent], template: `<g360-calendario-dias [dias]="dias()" (diasChange)="dias.set($event)" />` })
class Anfitrion { readonly dias = signal<DiaAlta[]>([]); }

describe('CalendarioDias', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 15)); // diciembre 2026
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { vi.useRealTimers(); http.verify(); });

  async function abrir() {
    const f = TestBed.createComponent(Anfitrion);
    await f.whenStable();
    http.expectOne(`${api}/vacaciones/config/feriados?anio=2026`).flush([
      { id: 1, fecha: '2026-12-25', nombre: 'Navidad', activo: true },
      { id: 2, fecha: '2026-12-08', nombre: 'Inactivo', activo: false },
    ]);
    await tick(f);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const dia = (fecha: string) => el.querySelector<HTMLButtonElement>(`[data-fecha="${fecha}"]`)!;
    return { f, el, dia };
  }

  it('Bloquea_fines_de_semana_y_feriados', async () => {
    const { dia } = await abrir();
    expect(dia('2026-12-05').disabled).toBe(true); // sabado
    expect(dia('2026-12-06').disabled).toBe(true); // domingo
    expect(dia('2026-12-25').disabled).toBe(true); // feriado activo
    expect(dia('2026-12-08').disabled).toBe(false); // feriado inactivo no bloquea
    expect(dia('2026-12-07').disabled).toBe(false);
  });

  it('Arma_dias_sueltos_con_medio_dia_y_suma_el_total', async () => {
    const { f, el, dia } = await abrir();
    dia('2026-12-10').click(); await tick(f); f.detectChanges();
    dia('2026-12-03').click(); await tick(f); f.detectChanges();
    dia('2026-12-21').click(); await tick(f); f.detectChanges();
    dia('2026-12-21').click(); await tick(f); f.detectChanges(); // segundo clic: medio dia
    expect(f.componentInstance.dias()).toEqual([
      { fecha: '2026-12-03', fraccion: 1 }, { fecha: '2026-12-10', fraccion: 1 }, { fecha: '2026-12-21', fraccion: 0.5 },
    ]);
    expect(el.querySelector('#total-dias')!.textContent).toContain('2.5');
    dia('2026-12-21').click(); await tick(f); f.detectChanges(); // tercer clic: quita
    expect(f.componentInstance.dias().length).toBe(2);
  });

  it('Navega_a_otro_anio_y_pide_sus_feriados', async () => {
    const { f, el } = await abrir();
    for (let i = 0; i < 1; i++) el.querySelector<HTMLButtonElement>('button[name="mes-siguiente"]')!.click();
    await tick(f);
    http.expectOne(`${api}/vacaciones/config/feriados?anio=2027`).flush([]);
    await tick(f);
    f.detectChanges();
    expect(el.querySelector('.cal-titulo')!.textContent).toContain('Enero 2027');
  });
});
