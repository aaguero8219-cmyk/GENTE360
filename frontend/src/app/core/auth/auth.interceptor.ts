import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { environment } from '@env/environment';
import { SesionStore } from './sesion.store';

/** Agrega el Bearer y, ante 401 fuera de /auth/*, cierra la sesion y vuelve a /login. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const sesion = inject(SesionStore);
  const router = inject(Router);
  const token = sesion.token();
  const esAuth = /\/auth\//.test(req.url);
  const esApi = req.url.startsWith(environment.apiBase);
  const peticion = token && esApi && !esAuth ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(peticion).pipe(
    catchError((e: unknown) => {
      const cuerpo = e instanceof HttpErrorResponse && e.error && typeof e.error === 'object' ? (e.error as { code?: string }) : null;
      if (e instanceof HttpErrorResponse && e.status === 409 && esApi && !esAuth
          && cuerpo?.code === 'cambio_clave_requerido' && !/\/me\/clave(\?|$)/.test(req.url)) {
        void router.navigate(['/cambiar-clave']);
      } else if (e instanceof HttpErrorResponse && e.status === 401 && esApi && !esAuth) {
        sesion.salir();
        void router.navigate(['/login']);
      }
      return throwError(() => e);
    }),
  );
};
