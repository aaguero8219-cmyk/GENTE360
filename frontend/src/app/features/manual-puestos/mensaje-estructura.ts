import { HttpErrorResponse } from '@angular/common/http';
import { mensajeAccion } from '@core/api/errores-api';

/** Texto de un error de la estructura organizacional: el 409/400 del API trae `mensaje` y se muestra tal cual. */
export function mensajeEstructura(e: unknown, accion: string): string {
  if (e instanceof HttpErrorResponse && e.error && typeof e.error === 'object') {
    const m = (e.error as { mensaje?: unknown }).mensaje;
    if (typeof m === 'string' && m) return m;
  }
  return mensajeAccion(e, accion);
}

/** Fecha de hoy (local) como yyyy-MM-dd. */
export function hoyIso(): string {
  const d = new Date();
  const dos = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${dos(d.getMonth() + 1)}-${dos(d.getDate())}`;
}

/** Dia siguiente de una fecha yyyy-MM-dd (aritmetica de calendario, sin zona horaria). */
export function diaSiguienteIso(iso: string): string {
  const [a, m, d] = iso.split('-').map(Number);
  const x = new Date(Date.UTC(a, m - 1, d + 1));
  return x.toISOString().slice(0, 10);
}

/** Dia anterior de una fecha yyyy-MM-dd (espejo de diaSiguienteIso). */
export function diaAnteriorIso(iso: string): string {
  const [a, m, d] = iso.split('-').map(Number);
  const x = new Date(Date.UTC(a, m - 1, d - 1));
  return x.toISOString().slice(0, 10);
}

/** Forma canonica de un numero decimal en texto para mostrar o comparar ("65.0000" -> "65"). Lo que no es decimal se devuelve igual. */
export function numeroCanonico(s: string | null | undefined): string {
  const t = (s ?? '').trim();
  const m = /^(\d+)(?:\.(\d*))?$/.exec(t);
  if (!m) return t;
  const e = m[1].replace(/^0+(?=\d)/, '');
  const f = (m[2] ?? '').replace(/0+$/, '');
  return f ? `${e}.${f}` : e;
}

/**
 * Monto en texto decimal ("1250000.00") a lectura en colones: "\u20a1 1 250 000,00" (separador de miles y espacio tras el signo
 * son espacios duros). Trabaja sobre el texto, sin punto flotante; redondea a 2 decimales (mitad hacia afuera del cero).
 * Lo que no es un decimal simple se devuelve igual.
 */
export function formatoColones(s: string | null | undefined): string {
  const t = (s ?? '').trim();
  const m = /^(-?)(\d+)(?:\.(\d+))?$/.exec(t);
  if (!m) return s ?? '';
  const frac = (m[3] ?? '').padEnd(2, '0');
  let unidades = BigInt(m[2] + frac.slice(0, 2));
  if (frac.length > 2 && frac.charCodeAt(2) >= 53) unidades += 1n;
  const txt = unidades.toString().padStart(3, '0');
  const entero = txt.slice(0, -2).replace(/\B(?=(\d{3})+(?!\d))/g, '\u00a0');
  const signo = m[1] && unidades !== 0n ? '-' : '';
  return `${signo}\u20a1\u00a0${entero},${txt.slice(-2)}`;
}
