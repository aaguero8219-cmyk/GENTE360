import { estimar, etiquetaTipo, horasValidas, tipoProbable, totalHoras } from './estimacion';

describe('estimacion en vivo de horas extra', () => {
  it('domingo_es_FeriadoDescanso_y_otro_dia_Ordinaria', () => {
    expect(tipoProbable('2026-12-20')).toBe('FeriadoDescanso'); // domingo
    expect(tipoProbable('2026-12-21')).toBe('Ordinaria'); // lunes
    expect(tipoProbable('')).toBeNull();
  });

  it('horas_validas_exige_mayor_que_cero_hasta_24_y_2_decimales', () => {
    expect(horasValidas('2.5')).toBe(2.5);
    expect(horasValidas('0')).toBeNull();
    expect(horasValidas('25')).toBeNull();
    expect(horasValidas('1.234')).toBeNull();
    expect(horasValidas('')).toBeNull();
  });

  it('total_suma_solo_lineas_validas', () => {
    expect(totalHoras([{ fecha: '2026-12-21', horas: '2' }, { fecha: '2026-12-22', horas: '1.5' }, { fecha: '', horas: 'x' }])).toBe(3.5);
    expect(estimar([{ fecha: '2026-12-20', horas: '4' }])[0]).toEqual({ fecha: '2026-12-20', horas: 4, tipo: 'FeriadoDescanso' });
    expect(etiquetaTipo('FeriadoDescanso')).toBe('Feriado/Descanso');
  });
});
