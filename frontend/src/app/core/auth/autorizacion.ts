import { Injectable, computed, inject } from '@angular/core';
import { SesionStore } from './sesion.store';

/** Recursos sin bypass de administracion: el marcador * no los cubre; deben venir explicitos en el claim (igual que la API). */
const RECURSOS_RESERVADOS = ['planilla'];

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

  /**
   * Gating fino de la UI por permiso (recurso.accion). Con el claim "permisos": lo contiene o trae el marcador "*" (admin).
   * Sin claim (token antiguo): cae al rol admin de la institucion. Los recursos reservados solo se conceden si el claim los
   * trae explicitos (ni * ni un token antiguo los cubren). La API sigue siendo la autoridad.
   */
  tienePermiso(permiso: string): boolean {
    const u = this.sesion.usuario();
    if (!u || u.institucionId === null) return false;
    if (RECURSOS_RESERVADOS.includes(permiso.split('.')[0])) return u.permisos?.includes(permiso) ?? false;
    if (u.permisos) return u.permisos.includes('*') || u.permisos.includes(permiso);
    return this.esAdminInstitucion();
  }
}
