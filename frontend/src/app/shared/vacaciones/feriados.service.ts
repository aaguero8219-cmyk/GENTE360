import { Injectable, inject } from '@angular/core';
import { VacacionesConfigApi } from '@core/api/vacaciones.api';

/** Feriados activos por anio (fecha yyyy-MM-dd -> nombre), consultados una sola vez por anio. */
@Injectable({ providedIn: 'root' })
export class FeriadosService {
  private readonly config = inject(VacacionesConfigApi);
  private readonly cache = new Map<number, Promise<Record<string, string>>>();

  delAnio(anio: number): Promise<Record<string, string>> {
    let p = this.cache.get(anio);
    if (!p) {
      p = this.config.feriados(anio).then(lista => {
        const r: Record<string, string> = {};
        for (const f of lista) if (f.activo) r[f.fecha.slice(0, 10)] = f.nombre;
        return r;
      });
      p.catch(() => this.cache.delete(anio)); // si falla, se reintenta luego; la API igual rechaza un feriado
      this.cache.set(anio, p);
    }
    return p;
  }
}
