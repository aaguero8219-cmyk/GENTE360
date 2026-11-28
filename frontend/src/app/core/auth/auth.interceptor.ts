import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { SesionStore } from './sesion.store';

/** Agrega el Bearer y, ante 401 fuera de /auth/*, cierra la sesion y vuelve a /login. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const sesion = inject(SesionStore);
  const router = inject(Router);
  const token = sesion.token();
  const peticion = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;
  const esAuth = /\/auth\//.test(req.url);

  return next(peticion).pipe(
    catchError((e: unknown) => {
      if (e instanceof HttpErrorResponse && e.status === 401 && !esAuth) {
        sesion.salir();
        void router.navigate(['/login']);
      }
      return throwError(() => e);
    }),
  );
};
