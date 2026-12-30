import { formatoColones } from './mensaje-estructura';

describe('formatoColones', () => {
  const N = '\u00a0';
  it('formatea_texto_decimal_con_miles_y_coma', () => {
    expect(formatoColones('1250000.00')).toBe(`\u20a1${N}1${N}250${N}000,00`);
    expect(formatoColones('812500.00')).toBe(`\u20a1${N}812${N}500,00`);
    expect(formatoColones('0.26')).toBe(`\u20a1${N}0,26`);
  });
  it('lleva_a_dos_decimales_sin_flotantes', () => {
    expect(formatoColones('18000')).toBe(`\u20a1${N}18${N}000,00`);
    expect(formatoColones('18000.0000')).toBe(`\u20a1${N}18${N}000,00`);
    expect(formatoColones('0.005')).toBe(`\u20a1${N}0,01`);
    expect(formatoColones('9.999')).toBe(`\u20a1${N}10,00`);
  });
  it('devuelve_igual_lo_que_no_es_decimal', () => {
    expect(formatoColones('abc')).toBe('abc');
    expect(formatoColones('')).toBe('');
    expect(formatoColones('1,5')).toBe('1,5');
  });
});
