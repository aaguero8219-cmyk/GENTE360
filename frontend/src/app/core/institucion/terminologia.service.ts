import { Injectable, inject } from '@angular/core';
import { InstitucionActualService } from './institucion-actual.service';

/** Textos por defecto cuando la institucion no configura el termino (minuscula, singular). */
const POR_DEFECTO: Record<string, string> = {
  persona: 'persona',
  unidad: 'unidad',
  cargo: 'cargo',
  vinculo: 'v\u00ednculo',
};

/** Terminologia configurable por institucion. Lee signals: usar en plantillas con OnPush. */
@Injectable({ providedIn: 'root' })
export class TerminologiaService {
  private readonly institucion = inject(InstitucionActualService);

  /** Texto del termino (singular); la configuracion de la institucion gana sobre el valor por defecto. */
  t(clave: string): string {
    return this.institucion.terminologia()[clave] ?? POR_DEFECTO[clave] ?? clave;
  }

  /** Plural: usa la clave `<clave>s` si se configuro; si no, agrega "s" (o "es" tras consonante). */
  plural(clave: string): string {
    const propio = this.institucion.terminologia()[clave + 's'];
    if (propio) return propio;
    const s = this.t(clave);
    return /[aeiou\u00e1\u00e9\u00ed\u00f3\u00fa]$/i.test(s) ? s + 's' : s + 'es';
  }

  /** Primera letra en mayuscula (para titulos). */
  mayus(clave: string, plural = false): string {
    const s = plural ? this.plural(clave) : this.t(clave);
    return s.charAt(0).toUpperCase() + s.slice(1);
  }
}
