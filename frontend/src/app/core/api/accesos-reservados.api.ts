import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';

/**
 * Acceso que un rol otorga y aun no confirma una persona custodia. Con claveTemporal en true el acceso no se
 * puede confirmar todavia (la API lo vuelve a validar).
 */
export interface AccesoPorConfirmar {
  usuarioId: number; nombre: string; correo: string; recurso: string; accion: string; rol: string;
  claveTemporal?: boolean; esCustodio?: boolean;
}

/** Vinculo usuario-persona que una persona custodia confirma para que la persona vea su propia planilla. */
export interface VinculoPorConfirmar {
  usuarioId: number; nombre: string; correo: string; personaId: number; persona: string; claveTemporal: boolean;
}

export type EstadoAccesoReservado = 'Confirmado' | 'Suspendido';

export interface AccesoRegistrado {
  usuarioId: number; nombre: string; correo: string; recurso: string; accion: string; estado: EstadoAccesoReservado;
  confirmadoPor: number; confirmadoEn: string; motivoSuspension: string | null;
}

export interface ListaAccesos { pendientes: AccesoPorConfirmar[]; registrados: AccesoRegistrado[] }

/** Custodia de accesos reservados (p. ej. planilla). La API autoriza por custodia vigente, nunca por rol de administracion. */
@Injectable({ providedIn: 'root' })
export class AccesosReservadosApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  listar(recurso: string): Promise<ListaAccesos> { return this.api.get(`/accesos-reservados/${recurso}`); }

  /** Confirmar exige declarar que se verifico con la persona y reautenticacion (step-up "acceso_reservado"). */
  async confirmar(recurso: string, usuarioId: number, accion: string): Promise<void> {
    await this.stepUp.post(`/accesos-reservados/${recurso}/confirmar`, { usuarioId, accion, verificado: true });
  }

  vinculos(recurso: string): Promise<VinculoPorConfirmar[]> { return this.api.get(`/accesos-reservados/${recurso}/vinculos`); }

  /** Confirmar el vinculo exige declarar la verificacion con la persona y reautenticacion (step-up "vinculo_persona"). */
  async confirmarVinculo(recurso: string, usuarioId: number): Promise<void> {
    await this.stepUp.post(`/accesos-reservados/${recurso}/vinculos/${usuarioId}/confirmar`, { verificado: true });
  }

  async revocar(recurso: string, usuarioId: number, accion: string | null, motivo: string): Promise<void> {
    await this.api.post(`/accesos-reservados/${recurso}/revocar`, { usuarioId, accion, motivo });
  }
}
