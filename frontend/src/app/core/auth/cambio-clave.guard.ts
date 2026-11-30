import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { SesionStore } from './sesion.store';

/** Si la cuenta debe cambiar su clave, no deja pasar al cascaron: manda a /cambiar-clave. */
export const cambioClaveGuard: CanActivateFn = () => {
  const s = inject(SesionStore);
  return s.debeCambiarClave() ? inject(Router).createUrlTree(['/cambiar-clave']) : true;
};
