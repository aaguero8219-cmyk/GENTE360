import { Beneficiario, CambiosDatos, ContactoEmergencia } from '@core/api/actualizaciones.api';
import { Dependiente } from '@core/api/expediente.api';
import { ESTADOS_CIVILES, PARENTESCOS, SEXOS, textoCatalogo } from '@core/api/personas.api';

export interface FilaDiff { campo: string; anterior: string; propuesto: string }

const ESCALARES: [keyof CambiosDatos, string][] = [
  ['nombre', 'Nombre'], ['primerApellido', 'Primer apellido'], ['segundoApellido', 'Segundo apellido'],
  ['fechaNacimiento', 'Fecha de nacimiento'], ['tipoIdentificacion', 'Tipo de identificaci\u00f3n'],
  ['numeroIdentificacion', 'N\u00famero de identificaci\u00f3n'],
  ['estadoCivil', 'Estado civil'], ['nacionalidad', 'Nacionalidad'], ['sexo', 'Sexo'],
];

/** Campos cuyo valor es un codigo de catalogo: se muestran con su etiqueta. */
const TEXTO: Partial<Record<keyof CambiosDatos, (v: string) => string>> = {
  estadoCivil: v => textoCatalogo(ESTADOS_CIVILES, v), sexo: v => textoCatalogo(SEXOS, v),
};

const contacto = (c: ContactoEmergencia) => `${c.nombre} (${c.parentesco}) ${c.telefono}`;
const beneficiario = (b: Beneficiario) => `${b.nombre} - ${b.identificacion} (${b.parentesco}) ${b.porcentaje}%`;
const dependiente = (d: Dependiente) => `${d.nombre} - ${d.numeroIdentificacion} (${PARENTESCOS[d.parentesco] ?? d.parentesco})${d.esCargaFamiliar ? ', carga familiar' : ''}${d.tieneDiscapacidad ? ', discapacidad' : ''}`;
const lista = <T>(l: T[], f: (x: T) => string) => (l.length ? l.map(f).join('; ') : '(vac\u00edo)');

/** Una fila por cada campo presente en `cambios`, con su valor anterior (o guion si no se conoce). */
export function filasDiff(cambios: CambiosDatos, anteriores: CambiosDatos): FilaDiff[] {
  const filas: FilaDiff[] = [];
  for (const [k, etiqueta] of ESCALARES) {
    const nuevo = cambios[k];
    if (nuevo === undefined || nuevo === null || nuevo === '') continue;
    const antes = anteriores[k];
    const fmt = TEXTO[k] ?? ((v: string) => v);
    filas.push({ campo: etiqueta, anterior: antes ? fmt(String(antes)) : '\u2014', propuesto: fmt(String(nuevo)) });
  }
  if (cambios.contactosEmergencia) {
    filas.push({ campo: 'Contactos de emergencia', anterior: anteriores.contactosEmergencia ? lista(anteriores.contactosEmergencia, contacto) : '\u2014', propuesto: lista(cambios.contactosEmergencia, contacto) });
  }
  if (cambios.beneficiarios) {
    filas.push({ campo: 'Beneficiarios', anterior: anteriores.beneficiarios ? lista(anteriores.beneficiarios, beneficiario) : '\u2014', propuesto: lista(cambios.beneficiarios, beneficiario) });
  }
  if (cambios.dependientes) {
    filas.push({ campo: 'Dependientes', anterior: anteriores.dependientes ? lista(anteriores.dependientes, dependiente) : '\u2014', propuesto: lista(cambios.dependientes, dependiente) });
  }
  return filas;
}
