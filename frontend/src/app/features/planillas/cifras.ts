import { HttpErrorResponse } from '@angular/common/http';
import { mensajeAccion } from '@core/api/errores-api';

/**
 * Cifras de planilla: viajan como TEXTO con punto decimal y NUNCA pasan por number/double. Las conversiones entre
 * porcentaje y decimal mueven el punto dos posiciones sobre la cadena de digitos.
 *
 * Forma canonica que se envia: sin ceros sobrantes a la derecha ni a la izquierda ("10" % -> "0.1", "100" % -> "1",
 * "0" % -> "0"). La API acepta cualquier escala; esta forma es estable y facil de comparar en las pruebas.
 */

const PORCENTAJE = /^(\d+)(?:\.(\d+))?$/;
const MONTO = /^\d{1,16}(\.\d{1,2})?$/;

/** Decimales que admite la API para una tasa (numeric(9,6)); en porcentaje son dos menos. */
const DECIMALES_TASA = 6;

/** Quita ceros sobrantes: "007.500" -> "7.5", "0.000" -> "0". */
function normalizar(entero: string, fraccion: string): string {
  const e = entero.replace(/^0+(?=\d)/, '') || '0';
  const f = fraccion.replace(/0+$/, '');
  return f ? `${e}.${f}` : e;
}

/** Mueve el punto decimal de "entero.fraccion" n posiciones (negativo = a la izquierda) sin aritmetica. */
function moverPunto(entero: string, fraccion: string, n: number): string {
  const digitos = entero + fraccion;
  const punto = entero.length + n;
  if (punto <= 0) return normalizar('0', '0'.repeat(-punto) + digitos);
  if (punto >= digitos.length) return normalizar(digitos + '0'.repeat(punto - digitos.length), '');
  return normalizar(digitos.slice(0, punto), digitos.slice(punto));
}

/**
 * Porcentaje escrito por la persona ("4.33") a tasa decimal como texto exacto ("0.0433"). null si no es un numero con
 * punto decimal, si supera 100 o si tiene mas decimales de los que la API guarda.
 */
export function porcentajeADecimal(porcentaje: string): string | null {
  const m = PORCENTAJE.exec((porcentaje ?? '').trim());
  if (!m) return null;
  const entero = m[1];
  const fraccion = m[2] ?? '';
  if (fraccion.replace(/0+$/, '').length > DECIMALES_TASA - 2) return null;
  const decimal = moverPunto(entero, fraccion, -2);
  // Rango [0, 1] comparando texto: la parte entera solo puede ser 0, o 1 exacto.
  const [e, f] = decimal.split('.');
  if (e !== '0' && !(e === '1' && !f)) return null;
  return decimal;
}

/** Tasa decimal guardada ("0.0433") a porcentaje para mostrar ("4.33"). Si no es una cifra valida la devuelve tal cual. */
export function decimalAPorcentaje(decimal: string): string {
  const m = PORCENTAJE.exec((decimal ?? '').trim());
  if (!m) return decimal;
  return moverPunto(m[1], m[2] ?? '', 2);
}

/** Monto como texto: digitos con punto decimal, hasta 16 enteros y 2 decimales, no negativo. */
export function montoValido(monto: string): boolean {
  return MONTO.test((monto ?? '').trim());
}

/**
 * Monto que la API manda como texto ("1050000.00") a colones con separador de miles y coma decimal, sin pasar por number
 * (mismo formato que `colones` del detalle de la escala). Vacio o nulo como raya; un texto que no es monto se muestra tal cual.
 */
export function colonesTexto(monto: string | null | undefined): string {
  const m = /^(-?)(\d+)(?:\.(\d{1,2}))?$/.exec((monto ?? '').trim());
  if (!monto || !m) return monto || '\u2014';
  const ent = (m[2].replace(/^0+(?=\d)/, '')).replace(/\B(?=(\d{3})+(?!\d))/g, ' ');
  return `${m[1]}\u20a1${ent},${(m[3] ?? '').padEnd(2, '0')}`;
}

/** YYYY-MM-DD a DD/MM/YYYY, sin pasar por Date (evita el corrimiento de zona horaria). */
export function fechaCr(iso: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso ?? '');
  return m ? `${m[3]}/${m[2]}/${m[1]}` : '';
}

/** La propuesta es de quien consulta (claim sub del token): esa persona no la aprueba ni la rechaza. */
export function esPropia(propuestoPor: number, sub: string | undefined): boolean {
  return sub !== undefined && String(propuestoPor) === sub;
}

/**
 * Mensaje de error de las pantallas de planilla. Los endpoints de planilla responden {codigo, mensaje} (o {mensaje}) en
 * 403/409/422, y algunos 403 heredados un ProblemDetails con detail: se muestra el texto del servidor; sin texto, el
 * mensaje generico de la app. En un 400 solo se toma `mensaje` (p. ej. columna_no_vigente, tipo_dato_inmutable); un 400 sin
 * el (validacion del framework) sigue con el mensaje generico.
 */
export function mensajePlanillas(e: unknown, accion: string): string {
  if (e instanceof HttpErrorResponse && e.status === 400 && e.error && typeof e.error === 'object') {
    const m = (e.error as { mensaje?: unknown }).mensaje;
    if (typeof m === 'string' && m) return m;
  }
  if (e instanceof HttpErrorResponse && [403, 409, 422].includes(e.status)) {
    const c = (e.error && typeof e.error === 'object' ? e.error : {}) as Record<string, unknown>;
    for (const k of ['mensaje', 'error', 'motivo', 'detail']) {
      const v = c[k];
      if (typeof v === 'string' && v) return v;
    }
    if (e.status === 422) return 'El servidor no pudo procesar la solicitud. Revise los datos.';
  }
  return mensajeAccion(e, accion);
}

/** Texto de un valor de parametro para tablas: tasas en porcentaje, montos en colones, tramos uno por uno. */
export function textoValor(tipo: string, valor: { tasa?: string; monto?: string; tramos?: { desde: string; hasta: string | null; tasa: string }[] }): string {
  if (tipo === 'Tasa' && valor?.tasa !== undefined) return `${decimalAPorcentaje(valor.tasa)} %`;
  if (tipo === 'Monto' && valor?.monto !== undefined) return `\u20a1${valor.monto}`;
  if (tipo === 'Tramos' && Array.isArray(valor?.tramos)) {
    return valor.tramos
      .map((t) => `${t.desde} a ${t.hasta ?? 'en adelante'}: ${decimalAPorcentaje(t.tasa)} %`)
      .join('; ');
  }
  return JSON.stringify(valor ?? null);
}

/** Estado de una propuesta en texto (no solo color). */
export function textoEstado(estado: string): string {
  return estado === 'Propuesto' ? 'Propuesto, por aprobar' : estado === 'Anulado' ? 'Anulado, no rige' : estado;
}

/** Clase visual del estado (acompana al texto, nunca lo reemplaza). */
export function claseEstado(estado: string): string {
  return estado === 'Aprobado' ? 'b-ok' : estado === 'Rechazado' || estado === 'Anulado' ? 'b-gris' : 'b-av';
}

/** Monto (texto con punto decimal) para mostrar: miles separados por espacio fino y coma decimal. Solo opera sobre la cadena: no calcula. */
export function colones(monto: string | null | undefined): string {
  const m = /^(-?)(\d+)(?:\.(\d+))?$/.exec((monto ?? '').trim());
  if (!m) return '';
  const miles = m[2].replace(/\B(?=(\d{3})+(?!\d))/g, '\u00a0');
  return `${m[1]}\u20a1${miles}${m[3] ? ',' + m[3] : ''}`;
}

/** Lo que una rebaja descuenta, en una frase: el monto, el porcentaje o el saldo de la parte embargable. */
export function valorRebajo(x: { forma: string; monto: string | null; tasa: string | null; saldoInicial: string | null }): string {
  if (x.forma === 'MontoFijo') return colones(x.monto);
  if (x.forma === 'Porcentaje') return x.tasa ? `${decimalAPorcentaje(x.tasa)} %` : '';
  return `Parte embargable, saldo ${colones(x.saldoInicial)}`;
}
