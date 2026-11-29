import { Injectable, computed, inject } from '@angular/core';
import { SesionStore } from './sesion.store';

/** Permisos para la UI (solo ocultan controles; la API es quien autoriza). */
@Injectable({ providedIn: 'root' })
export class Autorizacion {
  private readonly sesion = inject(SesionStore);

  private tieneRol(rol: string): boolean {
    return (this.sesion.usuario()?.roles ?? []).some((r) => r.toLowerCase() === rol);
  }

  /** Admin de plataforma: rol admin_plataforma y sin institucion. */
  readonly esAdminPlataforma = computed(() => {
    const u = this.sesion.usuario();
    return !!u && u.institucionId === null && this.tieneRol('admin_plataforma');
  });

  /** Admin de institucion: rol admin dentro de una institucion. */
  readonly esAdminInstitucion = computed(() => {
    const u = this.sesion.usuario();
    return !!u && u.institucionId !== null && this.tieneRol('admin');
  });

  /** El admin de la institucion tiene todos los permisos; el resto, solo los del claim "permisos" si existe. */
  puede(permiso: string): boolean {
    const u = this.sesion.usuario();
    if (!u || u.institucionId === null) return false;
    return this.esAdminInstitucion() || (u.permisos ?? []).includes(permiso);
  }
}
