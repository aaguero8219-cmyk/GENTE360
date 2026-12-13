import { TestBed } from '@angular/core/testing';
import { SaldoPeriodosComponent } from './saldo-periodos';
import { SaldoVacaciones } from '@core/api/vacaciones.api';

describe('SaldoPeriodos', () => {
  it('Lista_periodos_viejo_a_nuevo_con_el_en_curso_proporcional', async () => {
    const saldo: SaldoVacaciones = {
      periodos: [
        { anioOrdinal: 2, fechaInicio: '2026-02-12', fechaFin: null, cerrado: false, devengado: 7.5, consumido: 1, reintegrado: 0, disponible: 6.5 },
        { anioOrdinal: 1, fechaInicio: '2025-02-12', fechaFin: '2026-02-11', cerrado: true, devengado: 12, consumido: 10, reintegrado: 1, disponible: 3 },
      ],
      totalDisponible: 9.5, reservado: 0, tienePrograma: true, solicitudes: [],
    };
    const f = TestBed.createComponent(SaldoPeriodosComponent);
    f.componentRef.setInput('saldo', saldo);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    const filas = [...el.querySelectorAll('#periodos tbody tr')];
    expect(filas.length).toBe(2);
    expect(filas[0].textContent).toContain('A\u00f1o 1');
    expect(filas[0].textContent).toContain('12/02/2025');
    expect(filas[0].textContent).not.toContain('proporcional');
    expect(filas[1].textContent).toContain('A\u00f1o 2');
    expect(filas[1].textContent).toContain('proporcional');
    expect(filas[1].textContent).toContain('en curso');
    expect(el.querySelector('#disponible')!.textContent).toContain('9.5');
  });
});
