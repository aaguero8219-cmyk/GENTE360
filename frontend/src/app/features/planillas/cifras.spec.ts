import { HttpErrorResponse } from '@angular/common/http';
import { claseEstado, colonesTexto, decimalAPorcentaje, esPropia, mensajePlanillas, montoValido, porcentajeADecimal, textoEstado } from './cifras';

describe('Cifras de planilla (texto exacto, sin aritmetica de punto flotante)', () => {
  it('reconoce_el_estado_anulado_de_un_perfil_de_pago', () => {
    expect(textoEstado('Anulado')).toBe('Anulado, no rige');
    expect(claseEstado('Anulado')).toBe('b-gris');
    expect(textoEstado('Aprobado')).toBe('Aprobado');
    expect(claseEstado('Propuesto')).toBe('b-av');
  });

  it('convierte_porcentaje_a_decimal_como_texto', () => {
    expect(porcentajeADecimal('4.33')).toBe('0.0433');
    expect(porcentajeADecimal('10')).toBe('0.1');
    expect(porcentajeADecimal('10.00')).toBe('0.1');
    expect(porcentajeADecimal('0.5')).toBe('0.005');
    expect(porcentajeADecimal('100')).toBe('1');
    expect(porcentajeADecimal('0')).toBe('0');
    expect(porcentajeADecimal('9.25')).toBe('0.0925');
    expect(porcentajeADecimal('0.0001')).toBe('0.000001');
    expect(porcentajeADecimal(' 26.33 ')).toBe('0.2633');
  });

  it('rechaza_porcentajes_mal_formados_o_fuera_de_rango', () => {
    for (const x of ['', 'abc', '4,33', '-1', '1e2', '100.01', '101', '4.33333', '+4']) expect(porcentajeADecimal(x)).toBeNull();
  });

  it('convierte_decimal_a_porcentaje_para_mostrar', () => {
    expect(decimalAPorcentaje('0.0433')).toBe('4.33');
    expect(decimalAPorcentaje('0.1')).toBe('10');
    expect(decimalAPorcentaje('0.10')).toBe('10');
    expect(decimalAPorcentaje('1')).toBe('100');
    expect(decimalAPorcentaje('0')).toBe('0');
    expect(decimalAPorcentaje('0.000001')).toBe('0.0001');
    expect(decimalAPorcentaje('0.2633')).toBe('26.33');
  });

  it('valida_montos_como_texto_con_punto_y_hasta_dos_decimales', () => {
    expect(montoValido('1720.00')).toBe(true);
    expect(montoValido('923000')).toBe(true);
    expect(montoValido('1,5')).toBe(false);
    expect(montoValido('1.555')).toBe(false);
    expect(montoValido('-3')).toBe(false);
    expect(montoValido('')).toBe(false);
  });

  it('reconoce_la_propuesta_propia_por_el_sub_del_token', () => {
    expect(esPropia(7, '7')).toBe(true);
    expect(esPropia(7, '8')).toBe(false);
    expect(esPropia(7, undefined)).toBe(false);
  });

  it('usa_el_mensaje_del_servidor_en_409_422_y_403', () => {
    const e409 = new HttpErrorResponse({ status: 409, error: { mensaje: 'La propuesta ya fue resuelta.' } });
    expect(mensajePlanillas(e409, 'x')).toBe('La propuesta ya fue resuelta.');
    const e409b = new HttpErrorResponse({ status: 409, error: { error: 'Otro motivo.' } });
    expect(mensajePlanillas(e409b, 'x')).toBe('Otro motivo.');
    const e403 = new HttpErrorResponse({ status: 403, error: { detail: 'Quien propone no aprueba.' } });
    expect(mensajePlanillas(e403, 'x')).toBe('Quien propone no aprueba.');
    const e403sin = new HttpErrorResponse({ status: 403 });
    expect(mensajePlanillas(e403sin, 'aprobar')).toContain('aprobar');
  });

  it('en_un_400_usa_el_mensaje_del_servidor', () => {
    const e400 = new HttpErrorResponse({ status: 400, error: { codigo: 'tipo_dato_inmutable', mensaje: 'El tipo de dato no se puede cambiar.' } });
    expect(mensajePlanillas(e400, 'x')).toBe('El tipo de dato no se puede cambiar.');
    // Sin mensaje (validacion del framework): sigue el texto del API que ya leia mensajeAccion.
    const e400sin = new HttpErrorResponse({ status: 400, error: { errors: { campo: ['Dato requerido.'] } } });
    expect(mensajePlanillas(e400sin, 'x')).toBe('Dato requerido.');
  });

  it('formatea_montos_de_texto_a_colones_sin_number', () => {
    expect(colonesTexto('1050000.00')).toBe('\u20a11 050 000,00');
    expect(colonesTexto('840000.5')).toBe('\u20a1840 000,50');
    expect(colonesTexto('12345678901234567.89')).toBe('\u20a112 345 678 901 234 567,89');
    expect(colonesTexto(null)).toBe('\u2014');
    expect(colonesTexto('')).toBe('\u2014');
  });
});

describe('colones', () => {
  it('separa_miles_y_usa_coma_decimal_sin_calcular', async () => {
    const { colones } = await import('./cifras');
    expect(colones('1234567.50')).toBe('\u20a11\u00a0234\u00a0567,50');
    expect(colones('0.00')).toBe('\u20a10,00');
    expect(colones('-5000.00')).toBe('-\u20a15\u00a0000,00');
    expect(colones(null)).toBe('');
    expect(colones('abc')).toBe('');
  });
});
