import { HttpErrorResponse } from '@angular/common/http';

/** Traduce un error del API a un mensaje claro para la persona usuaria. */
export function mensajeError(e: unknown, mensaje401: string): string {
  if (e instanceof HttpErrorResponse) {
    if (e.status === 401) return mensaje401;
    if (e.status === 0) return 'No se pudo contactar al servidor. Verifique su conexión e intente de nuevo.';
    if (e.status === 429) return 'Demasiados intentos. Espere unos minutos e intente de nuevo.';
  }
  return 'Ocurrió un error inesperado. Intente de nuevo.';
}
