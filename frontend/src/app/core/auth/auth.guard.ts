import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { SesionStore } from './sesion.store';

export const authGuard: CanActivateFn = () => {
  const sesion = inject(SesionStore);
  return sesion.haySesion() ? true : inject(Router).createUrlTree(['/login']);
};
