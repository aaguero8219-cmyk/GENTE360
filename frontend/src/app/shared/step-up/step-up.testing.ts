import { inject } from '@angular/core';
import { ApiService } from '@core/api/api';
import { StepUpService } from './step-up.service';

/** Para specs de bandejas: la aprobacion pasa directo al API, sin abrir el dialogo de step-up. */
export function proveerStepUpDirecto() {
  return {
    provide: StepUpService,
    useFactory: () => {
      const api = inject(ApiService);
      return { post: (ruta: string, cuerpo: unknown) => api.post(ruta, cuerpo) };
    },
  };
}
