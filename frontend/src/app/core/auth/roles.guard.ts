import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { Autorizacion } from './autorizacion';

/** Solo admin de institucion (parametrizacion). La API vuelve a validar. */
export const adminInstitucionGuard: CanActivateFn = () =>
  inject(Autorizacion).esAdminInstitucion() ? true : inject(Router).createUrlTree(['/personas']);

/** Solo admin de plataforma (alta de instituciones). La API vuelve a validar. */
export const adminPlataformaGuard: CanActivateFn = () =>
  inject(Autorizacion).esAdminPlataforma() ? true : inject(Router).createUrlTree(['/personas']);

/** Exige un permiso fino (recurso.accion); sin el, redirige al inicio. La API vuelve a validar. */
export const permisoGuard = (codigo: string): CanActivateFn => () =>
  inject(Autorizacion).tienePermiso(codigo) ? true : inject(Router).createUrlTree(['/inicio']);
