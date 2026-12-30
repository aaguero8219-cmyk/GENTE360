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
