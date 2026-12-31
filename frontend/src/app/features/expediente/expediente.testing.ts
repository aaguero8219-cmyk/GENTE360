import { HttpTestingController } from '@angular/common/http/testing';

const PERIODOS_VACIOS = {
  corte: '2027-01-01', vacaciones: { tienePrograma: false, totalDisponible: 0, vigentes: [], agotados: [] },
  institucion: { nombre: 'IFAM', fechaIngreso: '2020-01-01', cumplidas: 0, reconocidas: 0, anios: [] }, reconocidasOtras: 0, registros: [],
};

/**
 * El resumen muestra ademas los periodos vigentes (/periodos), probados en periodos-anualidades.spec.ts.
 * El expediente renderiza DatosFamiliaresComponent, que pide /personas/{id}/dependientes (y /discapacidad si hay
 * discapacidad.ver). Esos casos se prueban en datos-familiares.spec.ts; en los specs del expediente se contestan vacios
 * de forma EXPLICITA para que http.verify() siga estricto con todo lo demas.
 */
export function atenderDatosFamiliares(http: HttpTestingController): void {
  for (const r of http.match(req => /\/personas\/\d+\/(dependientes|discapacidad|periodos)$/.test(req.url))) {
    if (!r.cancelled) r.flush(r.request.url.endsWith('/dependientes') ? [] : r.request.url.endsWith('/periodos') ? PERIODOS_VACIOS : null);
  }
}
