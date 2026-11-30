import { AltaSolicitudPermiso, SaldoTipoPermiso } from '@core/api/permisos.api';

export interface CamposPermiso {
  desde: string; hasta: string; fecha: string; horaInicio: string; horaFin: string; justificacion: string;
}

/** Arma el alta segun la unidad del tipo (Dias: rango; Horas: fecha + horas). Devuelve el error si falta algun dato. */
export function construirAlta(tipo: SaldoTipoPermiso | undefined, c: CamposPermiso): { alta?: AltaSolicitudPermiso; error?: string } {
  if (!tipo) return { error: 'Seleccione el tipo de permiso.' };
  const alta: AltaSolicitudPermiso = { tipoPermisoId: tipo.tipoPermisoId };
  if (tipo.unidad === 'Dias') {
    if (!c.desde || !c.hasta) return { error: 'Indique la fecha de inicio y la fecha final.' };
    if (c.hasta < c.desde) return { error: 'La fecha final no puede ser anterior a la de inicio.' };
    alta.fechaDesde = c.desde;
    alta.fechaHasta = c.hasta;
  } else {
    if (!c.fecha || !c.horaInicio || !c.horaFin) return { error: 'Indique la fecha, la hora de inicio y la hora final.' };
    if (c.horaFin <= c.horaInicio) return { error: 'La hora final debe ser posterior a la de inicio.' };
    alta.fecha = c.fecha;
    alta.horaInicio = c.horaInicio;
    alta.horaFin = c.horaFin;
  }
  const j = c.justificacion.trim();
  if (j) alta.justificacion = j;
  return { alta };
}

/** Solo Solicitada o Aprobada se pueden cancelar (los estados terminales no). */
export function puedeCancelarPermiso(estado: string): boolean { return estado === 'Solicitada' || estado === 'Aprobada'; }

/** Texto de cantidad con su unidad ("5 d\u00edas" / "2 horas"). */
export function textoCantidad(cantidad: number, unidad: string): string {
  return `${cantidad} ${unidad === 'Horas' ? 'horas' : 'd\u00edas'}`;
}

/** Periodo legible de una solicitud. */
export function textoPeriodo(s: { fechaDesde: string | null; fechaHasta: string | null; fecha: string | null; horaInicio: string | null; horaFin: string | null }): string {
  if (s.fecha) return `${s.fecha} ${(s.horaInicio ?? '').slice(0, 5)}\u2013${(s.horaFin ?? '').slice(0, 5)}`;
  return `${s.fechaDesde ?? ''} \u2013 ${s.fechaHasta ?? ''}`;
}
