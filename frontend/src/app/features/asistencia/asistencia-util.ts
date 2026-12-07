import { EstadoDia } from '@core/api/asistencia.api';

const ETIQUETAS: Record<EstadoDia, string> = {
  NoLaborable: 'No laborable', Feriado: 'Feriado', Completo: 'Completo', Tardia: 'Tard\u00eda',
  SalidaTemprana: 'Salida temprana', TardiaYSalidaTemprana: 'Tard\u00eda y salida temprana',
  MarcaIncompleta: 'Marca incompleta', AusenteJustificado: 'Ausente justificado',
  AusenteInjustificado: 'Ausente injustificado', EnCurso: 'En curso',
};

export const etiquetaEstado = (e: EstadoDia): string => ETIQUETAS[e] ?? e;

/** Clase de color de la nota/chip segun la gravedad del estado. */
export function claseEstado(e: EstadoDia): string {
  switch (e) {
    case 'Completo': case 'AusenteJustificado': return 'n-ok';
    case 'AusenteInjustificado': case 'MarcaIncompleta': return 'n-er';
    case 'Tardia': case 'SalidaTemprana': case 'TardiaYSalidaTemprana': return 'n-wa';
    default: return 'n-in';
  }
}

/** Fecha de hoy (yyyy-MM-dd) en la zona horaria de Costa Rica, la misma con la que el servidor registra la marca. */
export function hoyCR(): string {
  return new Date().toLocaleDateString('en-CA', { timeZone: 'America/Costa_Rica' });
}

/** "08:25:00" -> "08:25"; vacio si no hay hora. */
export const hhmm = (h: string | null | undefined): string => (h ? h.slice(0, 5) : '');
