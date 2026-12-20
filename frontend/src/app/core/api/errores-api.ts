import { HttpErrorResponse } from '@angular/common/http';

/** Cancelacion silenciosa: el usuario cerro el dialogo de re-verificacion (step-up). No es un error. */
export class StepUpCancelado extends Error {
  constructor() { super('step_up_cancelado'); this.name = 'StepUpCancelado'; }
}

interface CuerpoError { code?: string; error?: unknown; detail?: unknown; title?: unknown; errors?: unknown }

/** Texto del API (error, errors{}, detail o title) o cadena vacia si no trae ninguno. */
export function textoDelApi(e: HttpErrorResponse): string {
  const c = (e.error && typeof e.error === 'object' ? e.error : null) as CuerpoError | null;
  if (typeof c?.error === 'string' && c.error) return c.error;
  if (c?.errors && typeof c.errors === 'object') {
    const msgs = Object.values(c.errors as Record<string, unknown>).flat().filter((m): m is string => typeof m === 'string');
    if (msgs.length) return msgs.join(' ');
  }
  if (typeof c?.detail === 'string' && c.detail) return c.detail;
  if (typeof c?.title === 'string' && c.title) return c.title;
  return '';
}

/** Mensaje claro para una accion de escritura del expediente (400, 403, 404, 409, 413, sin red). */
export function mensajeAccion(e: unknown, accion: string): string {
  // Cancelar el step-up aborta en silencio: texto vacio = los banners (@if) no se muestran.
  if (e instanceof StepUpCancelado) return '';
  if (e instanceof HttpErrorResponse) {
    const t = textoDelApi(e);
    switch (e.status) {
      case 0: return 'No se pudo contactar al servidor. Verifique su conexi\u00f3n e intente de nuevo.';
      case 400: return t || 'Los datos enviados no son v\u00e1lidos. Revise el formulario.';
      // El interceptor ya cierra la sesion y redirige a /login ante un 401; este texto es respaldo.
      case 401: return 'Su sesi\u00f3n expir\u00f3. Inicie sesi\u00f3n de nuevo.';
      case 403: return `No tiene permiso para ${accion}.`;
      case 404: return 'No se encontr\u00f3 la persona o el recurso solicitado.';
      case 409: return t || 'La operaci\u00f3n entra en conflicto con datos existentes.';
      case 413: return 'El archivo supera el tama\u00f1o m\u00e1ximo permitido. Elija un archivo m\u00e1s liviano.';
    }
  }
  return 'Ocurri\u00f3 un error inesperado. Intente de nuevo.';
}
