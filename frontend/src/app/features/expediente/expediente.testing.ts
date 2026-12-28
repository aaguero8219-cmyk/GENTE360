import { HttpTestingController } from '@angular/common/http/testing';

/**
 * El expediente renderiza DatosFamiliaresComponent, que pide /personas/{id}/dependientes (y /discapacidad si hay
 * discapacidad.ver). Esos casos se prueban en datos-familiares.spec.ts; en los specs del expediente se contestan vacios
 * de forma EXPLICITA para que http.verify() siga estricto con todo lo demas.
 */
export function atenderDatosFamiliares(http: HttpTestingController): void {
  for (const r of http.match(req => /\/personas\/\d+\/(dependientes|discapacidad)$/.test(req.url))) {
    if (!r.cancelled) r.flush(r.request.url.endsWith('/dependientes') ? [] : null);
  }
}
