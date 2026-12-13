import { TestBed } from '@angular/core/testing';
import { Component, signal } from '@angular/core';
import { ReintegroDiasComponent } from './reintegro-dias';
import { DiaAlta, SolicitudVacaciones } from '@core/api/vacaciones.api';

const madre: SolicitudVacaciones = {
  id: 9, personaId: 7, fechaDesde: '2026-12-07', fechaHasta: '2026-12-09', diasHabiles: 2.5, estado: 'Aprobada',
  tipo: 'Madre', dias: [{ fecha: '2026-12-07', fraccion: 1 }, { fecha: '2026-12-08', fraccion: 0.5 }, { fecha: '2026-12-09', fraccion: 1 }],
};

@Component({
  imports: [ReintegroDiasComponent],
  template: `<g360-reintegro-dias [madre]="madre" [error]="error()" (confirmado)="enviado = $event" (cancelado)="cancelado = true" />`,
})
class Host { madre = madre; error = signal(''); enviado: DiaAlta[] | null = null; cancelado = false; }

describe('ReintegroDias', () => {
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const sel = (f: { nativeElement: unknown }, fecha: string) => el(f).querySelector<HTMLSelectElement>(`select[data-fecha="${fecha}"]`)!;
  const poner = (s: HTMLSelectElement, v: string) => { s.value = v; s.dispatchEvent(new Event('change')); };

  it('Lista_solo_los_dias_de_la_madre_con_tope_por_dia', async () => {
    const f = TestBed.createComponent(Host);
    await f.whenStable();
    expect(el(f).querySelectorAll('select').length).toBe(3);
    expect([...sel(f, '2026-12-08').options].map(o => o.value)).toEqual(['0', '0.5']);
    expect([...sel(f, '2026-12-07').options].map(o => o.value)).toEqual(['0', '0.5', '1']);
  });

  it('Envia_solo_los_dias_marcados', async () => {
    const f = TestBed.createComponent(Host);
    await f.whenStable();
    poner(sel(f, '2026-12-07'), '0.5');
    poner(sel(f, '2026-12-09'), '1');
    await f.whenStable();
    expect(el(f).querySelector('#total-reintegro')!.textContent).toContain('1.5');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    expect(f.componentInstance.enviado).toEqual([{ fecha: '2026-12-07', fraccion: 0.5 }, { fecha: '2026-12-09', fraccion: 1 }]);
  });

  it('Sin_dias_marcados_no_envia_y_avisa', async () => {
    const f = TestBed.createComponent(Host);
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await f.whenStable();
    expect(f.componentInstance.enviado).toBeNull();
    expect(el(f).textContent).toContain('Marque al menos un');
  });

  it('Muestra_el_error_del_backend_y_cancela', async () => {
    const f = TestBed.createComponent(Host);
    f.componentInstance.error.set('El dia ya tiene reintegro');
    await f.whenStable();
    expect(el(f).textContent).toContain('ya tiene reintegro');
    el(f).querySelector<HTMLButtonElement>('button[name="cancelar-reintegro"]')!.click();
    expect(f.componentInstance.cancelado).toBe(true);
  });
});
