import { Beneficiario, CambiosDatos, ContactoEmergencia } from '@core/api/actualizaciones.api';

export interface FilaDiff { campo: string; anterior: string; propuesto: string }

const ESCALARES: [keyof CambiosDatos, string][] = [
  ['nombre', 'Nombre'], ['primerApellido', 'Primer apellido'], ['segundoApellido', 'Segundo apellido'],
  ['fechaNacimiento', 'Fecha de nacimiento'], ['tipoIdentificacion', 'Tipo de identificaci\u00c3\u00b3n'],
  ['numeroIdentificacion', 'N\u00c3\u00bamero de identificaci\u00c3\u00b3n'],
];

const contacto = (c: ContactoEmergencia) => `${c.nombre} (${c.parentesco}) ${c.telefono}`;
const beneficiario = (b: Beneficiario) => `${b.nombre} - ${b.identificacion} (${b.parentesco}) ${b.porcentaje}%`;
const lista = <T>(l: T[], f: (x: T) => string) => (l.length ? l.map(f).join('; ') : '(vac\u00c3\u00ado)');

/** Una fila por cada campo presente en `cambios`, con su valor anterior (o guion si no se conoce). */
export function filasDiff(cambios: CambiosDatos, anteriores: CambiosDatos): FilaDiff[] {
  const filas: FilaDiff[] = [];
  for (const [k, etiqueta] of ESCALARES) {
    const nuevo = cambios[k];
    if (nuevo === undefined || nuevo === null || nuevo === '') continue;
    const antes = anteriores[k];
    filas.push({ campo: etiqueta, anterior: antes ? String(antes) : '\u00e2\u0080\u0094', propuesto: String(nuevo) });
  }
  if (cambios.contactosEmergencia) {
    filas.push({ campo: 'Contactos de emergencia', anterior: anteriores.contactosEmergencia ? lista(anteriores.contactosEmergencia, contacto) : '\u00e2\u0080\u0094', propuesto: lista(cambios.contactosEmergencia, contacto) });
  }
  if (cambios.beneficiarios) {
    filas.push({ campo: 'Beneficiarios', anterior: anteriores.beneficiarios ? lista(anteriores.beneficiarios, beneficiario) : '\u00e2\u0080\u0094', propuesto: lista(cambios.beneficiarios, beneficiario) });
  }
  return filas;
}
