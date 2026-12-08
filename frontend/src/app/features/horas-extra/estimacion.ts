import type { TipoHoraExtra } from '@core/api/horas-extra.api';

export interface LineaForm { fecha: string; horas: string }
export interface LineaEstimada { fecha: string; horas: number; tipo: TipoHoraExtra | null }

/**
 * Estimacion EN VIVO solo de lo que se conoce en el cliente: horas y tipo probable por día de la semana
 * (domingo = descanso). Los feriados, el salario, el factor, el costo y el tope los calcula el backend al crear;
 * el formulario no duplica esa lógica y muestra el resultado definitivo que devuelve la API.
 */
export function tipoProbable(fecha: string): TipoHoraExtra | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(fecha);
  if (!m) return null;
  const d = new Date(Date.UTC(+m[1], +m[2] - 1, +m[3]));
  if (Number.isNaN(d.getTime())) return null;
  return d.getUTCDay() === 0 ? 'FeriadoDescanso' : 'Ordinaria';
}

export function horasValidas(texto: string): number | null {
  const n = Number(texto);
  if (texto.trim() === '' || !Number.isFinite(n) || n <= 0 || n > 24) return null;
  return Math.abs(n * 100 - Math.round(n * 100)) < 1e-9 ? n : null;
}

export function estimar(lineas: LineaForm[]): LineaEstimada[] {
  return lineas.map(l => ({ fecha: l.fecha, horas: horasValidas(l.horas) ?? 0, tipo: tipoProbable(l.fecha) }));
}

export function totalHoras(lineas: LineaForm[]): number {
  return Math.round(estimar(lineas).reduce((a, l) => a + l.horas, 0) * 100) / 100;
}

export function etiquetaTipo(t: TipoHoraExtra | null): string {
  return t === 'FeriadoDescanso' ? 'Feriado/Descanso' : t === 'Ordinaria' ? 'Ordinaria' : '\u2014';
}
