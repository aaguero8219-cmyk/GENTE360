import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter } from '@angular/router';

import { authInterceptor } from '@core/auth/auth.interceptor';
import { TemaService } from '@core/tema/tema.service';
import { rutas } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(rutas),
    provideAppInitializer(() => inject(TemaService).aplicar()),
    provideHttpClient(withInterceptors([authInterceptor])),
  ],
};
