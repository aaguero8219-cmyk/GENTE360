import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { InstitucionActualService } from '@core/institucion/institucion-actual.service';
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

/**
 * Exige que el modulo este activo en la institucion (lista de modulos de GET /me/institucion). Espera a que la institucion
 * termine de cargar antes de decidir: si no, al recargar la pagina redirigiria siempre a /inicio. La API vuelve a validar.
 */
export const moduloGuard = (clave: string): CanActivateFn => async () => {
  const institucion = inject(InstitucionActualService);
  const router = inject(Router);
  await institucion.listo();
  return institucion.modulos().includes(clave) ? true : router.createUrlTree(['/inicio']);
};
