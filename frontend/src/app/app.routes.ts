import { Routes } from '@angular/router';
import { authGuard } from '@core/auth/auth.guard';
import { cambioClaveGuard } from '@core/auth/cambio-clave.guard';
import { adminInstitucionGuard, adminPlataformaGuard, moduloGuard, permisoGuard } from '@core/auth/roles.guard';
import { ShellComponent } from '@shared/layout/shell';
import { LoginComponent } from '@features/auth/login';
import { MfaComponent } from '@features/auth/mfa';
import { CambiarClaveComponent } from '@features/auth/cambiar-clave';
import { PersonasListaComponent } from '@features/personas/personas-lista';
import { PersonaFormComponent } from '@features/personas/persona-form';
import { ExpedienteComponent } from '@features/expediente/expediente';
import { ParametrizacionComponent } from '@features/parametrizacion/parametrizacion';
import { CatalogosComponent } from '@features/parametrizacion/catalogos';
import { OrganigramaComponent } from '@features/organigrama/organigrama';
import { ClasificacionComponent } from '@features/clasificacion/clasificacion';
import { ConfiguracionVacacionesComponent } from '@features/vacaciones/configuracion-vacaciones';
import { MisVacacionesComponent } from '@features/vacaciones/mis-vacaciones';
import { BandejaVacacionesComponent } from '@features/vacaciones/bandeja-vacaciones';
import { ColectivasVacacionesComponent } from '@features/vacaciones/colectivas-vacaciones';
import { EquipoAsistenciaComponent } from '@features/asistencia/equipo/equipo-asistencia';
import { BandejaAsistenciaComponent } from '@features/asistencia/bandeja/bandeja-asistencia';
import { JornadasComponent } from '@features/parametrizacion/jornadas/jornadas';
import { MarcarPaginaComponent } from '@features/asistencia/marcar/marcar-pagina';
import { MiAsistenciaComponent } from '@features/asistencia/mi-asistencia/mi-asistencia';
import { MisSolicitudesAsistenciaComponent } from '@features/asistencia/mis-solicitudes/mis-solicitudes';
import { MisPermisosComponent } from '@features/permisos/mis-permisos';
import { MisIncapacidadesComponent } from '@features/incapacidades/mis-incapacidades';
import { MiExpedienteComponent } from '@features/mi-expediente/mi-expediente';
import { BandejaPermisosComponent } from '@features/permisos/bandeja-permisos';
import { MisDatosComponent } from '@features/actualizaciones/mis-datos';
import { BandejaActualizacionesComponent } from '@features/actualizaciones/bandeja-actualizaciones';
import { ConfiguracionPermisosComponent } from '@features/permisos/configuracion-permisos';
import { ConfiguracionIncapacidadesComponent } from '@features/incapacidades/configuracion-incapacidades';
import { ConfiguracionTiposAprobacionComponent } from '@features/acciones-personal/configuracion-tipos-aprobacion';
import { ConfiguracionTiposAccionComponent } from '@features/acciones-personal/configuracion-tipos-accion';
import { ProponerAccionComponent } from '@features/acciones-personal/proponer';
import { BandejaAccionesComponent } from '@features/acciones-personal/bandeja';
import { SeguimientoAccionesComponent } from '@features/acciones-personal/seguimiento';
import { SolicitarHorasExtraComponent } from '@features/horas-extra/solicitar';
import { BandejaHorasExtraComponent } from '@features/horas-extra/bandeja';
import { MisSolicitudesHorasExtraComponent } from '@features/horas-extra/mis-solicitudes';
import { ReporteHorasExtraComponent } from '@features/horas-extra/reporte';
import { ConfigHorasExtraComponent } from '@features/horas-extra/config';
import { InstitucionesComponent } from '@features/parametrizacion/instituciones';
import { DashboardComponent } from '@features/dashboard/dashboard';
import { SeguridadComponent } from '@features/seguridad/seguridad';
import { UsuariosComponent } from '@features/usuarios/usuarios';
import { MisNotificacionesComponent } from '@features/notificaciones/mis-notificaciones';
import { PortalComponent } from '@features/portal/portal';
import { RolesComponent } from '@features/roles/roles';
import { TableroComponent } from '@features/tablero/tablero';
import { MiEquipoComponent } from '@features/equipo/mi-equipo';
import { PendientesEquipoComponent } from '@features/equipo/pendientes';
import { PlazasTableroComponent } from '@features/plazas/plazas-tablero';
import { PlazasListaComponent } from '@features/plazas/plazas-lista';
import { PlazaDetalleComponent } from '@features/plazas/plaza-detalle';
import { PlazaFormComponent } from '@features/plazas/plaza-form';
import { MisConstanciasComponent } from '@features/constancias/mis-constancias';
import { MisConstanciasOficialesComponent } from '@features/constancias/mis-constancias-oficiales';
import { BandejaConstanciasOficialesComponent } from '@features/constancias/bandeja-constancias-oficiales';
import { RetornoFirmaComponent } from '@features/firma/retorno-firma';
import { VerificarComponent } from '@features/constancias/verificar';
import { BandejaAtestadosComponent } from '@features/bandeja/bandeja-atestados';

export const rutas: Routes = [
  { path: 'login', component: LoginComponent },
  { path: 'mfa', component: MfaComponent },
  // Publica (la abre el QR de la constancia): sin sesion, fuera del cascaron.
  { path: 'verificar/:codigo', component: VerificarComponent },
  // Retorno de RUBRICA tras firmar: sin token, fuera del cascaron (el id es el de la solicitud, informativo).
  { path: 'firma/retorno/:id', component: RetornoFirmaComponent },
  { path: 'firma/retorno', component: RetornoFirmaComponent },
  { path: 'cambiar-clave', component: CambiarClaveComponent, canActivate: [authGuard] },
  // Rutas protegidas bajo el cascaron; los modulos siguientes cuelgan de aqui.
  {
    path: '', component: ShellComponent, canActivate: [authGuard, cambioClaveGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'inicio' },
      { path: 'inicio', component: DashboardComponent },
      { path: 'portal', component: PortalComponent },
      { path: 'seguridad', component: SeguridadComponent },
      { path: 'usuarios', component: UsuariosComponent, canActivate: [permisoGuard('usuarios.ver')] },
      { path: 'roles', component: RolesComponent, canActivate: [permisoGuard('roles.ver')] },
      { path: 'bandeja-atestados', component: BandejaAtestadosComponent, canActivate: [permisoGuard('atestados.verificar')] },
      { path: 'personas', component: PersonasListaComponent },
      { path: 'personas/nueva', component: PersonaFormComponent },
      { path: 'personas/:id', component: ExpedienteComponent },
      { path: 'parametrizacion', component: ParametrizacionComponent, canActivate: [adminInstitucionGuard] },
      { path: 'catalogos', component: CatalogosComponent },
      { path: 'organigrama', component: OrganigramaComponent, canActivate: [permisoGuard('organigrama.ver')] },
      { path: 'reclutamiento', loadComponent: () => import('@features/reclutamiento/reclutamiento').then((m) => m.ReclutamientoComponent), canActivate: [permisoGuard('reclutamiento.gestionar')] },
      { path: 'clasificacion', component: ClasificacionComponent, canActivate: [permisoGuard('catalogos.editar')] },
      { path: 'manual-puestos', loadComponent: () => import('@features/manual-puestos/manual-puestos-contenedor.component').then((m) => m.ManualPuestosContenedorComponent) },
      { path: 'manual-puestos/parametros', loadComponent: () => import('@features/manual-puestos/parametros-manual.component').then((m) => m.ParametrosManualComponent) },
      { path: 'manual-puestos/grados', loadComponent: () => import('@features/manual-puestos/catalogo-grados.component').then((m) => m.CatalogoGradosComponent), canActivate: [permisoGuard('catalogos.editar')] },
      { path: 'manual-puestos/aprobacion', loadComponent: () => import('@features/manual-puestos/aprobacion-manual.component').then((m) => m.AprobacionManualComponent), canActivate: [permisoGuard('manual-puestos.aprobar')] },
      { path: 'mis-vacaciones', component: MisVacacionesComponent },
      { path: 'mi-expediente', component: MiExpedienteComponent },
      // Carrera profesional (Inc 27): la pestaña de Mi expediente es autoservicio; reportes/migracion por carrera.gestionar; config por carrera.configurar.
      { path: 'mi-expediente/carrera', loadComponent: () => import('@features/carrera/mi-carrera.component').then((m) => m.MiCarreraComponent) },
      { path: 'carrera/reportes', loadComponent: () => import('@features/carrera/carrera-reportes.component').then((m) => m.CarreraReportesComponent), canActivate: [permisoGuard('carrera.gestionar')] },
      { path: 'carrera/migracion', loadComponent: () => import('@features/carrera/carrera-migracion.component').then((m) => m.CarreraMigracionComponent), canActivate: [permisoGuard('carrera.gestionar')] },
      { path: 'mi-expediente/carrera/recurso', loadComponent: () => import('@features/carrera/recurso-carrera.component').then((m) => m.RecursoCarreraComponent) },
      { path: 'mi-expediente/carrera/simulador', loadComponent: () => import('@features/carrera/simulador-carrera.component').then((m) => m.SimuladorCarreraComponent) },
      { path: 'mi-expediente/carrera/constancia', loadComponent: () => import('@features/carrera/constancia-carrera.component').then((m) => m.ConstanciaCarreraComponent) },
      { path: 'mi-expediente/carrera/solicitud', loadComponent: () => import('@features/carrera/solicitud-carrera.component').then((m) => m.SolicitudCarreraComponent) },
      { path: 'carrera/solicitudes', loadComponent: () => import('@features/carrera/estudio-carrera.component').then((m) => m.EstudioCarreraComponent), canActivate: [permisoGuard('carrera.gestionar', 'carrera.resolver', 'carrera.ver')] },
      { path: 'carrera/novedades', loadComponent: () => import('@features/carrera/novedades-carrera.component').then((m) => m.NovedadesCarreraComponent), canActivate: [permisoGuard('carrera.gestionar')] },
      { path: 'carrera/recursos', loadComponent: () => import('@features/carrera/recursos-bandeja.component').then((m) => m.RecursosBandejaComponent), canActivate: [permisoGuard('carrera.resolver')] },
      { path: 'mi-expediente/carrera/solicitudes', loadComponent: () => import('@features/carrera/mis-solicitudes.component').then((m) => m.MisSolicitudesCarreraComponent) },
      { path: 'nombramientos/jornadas', loadComponent: () => import('@features/parametrizacion/jornadas/jornadas-nombramientos').then((m) => m.JornadasNombramientosComponent), canActivate: [permisoGuard('personas.editar')] },
      { path: 'carrera/evaluaciones', loadComponent: () => import('@features/carrera/evaluacion-anual.component').then((m) => m.EvaluacionAnualComponent), canActivate: [permisoGuard('carrera.gestionar')] },
      { path: 'carrera/salario-referencia', loadComponent: () => import('@features/carrera/salario-referencia.component').then((m) => m.SalarioReferenciaComponent), canActivate: [permisoGuard('carrera.gestionar')] },
      { path: 'carrera/configuracion', loadComponent: () => import('@features/carrera/carrera-config.component').then((m) => m.CarreraConfigComponent), canActivate: [permisoGuard('carrera.configurar')] },
      { path: 'vacaciones/bandeja', component: BandejaVacacionesComponent },
      { path: 'vacaciones/configuracion', component: ConfiguracionVacacionesComponent, canActivate: [permisoGuard('vacaciones.configurar')] },
      { path: 'vacaciones/colectivas', component: ColectivasVacacionesComponent, data: { modo: 'generar' }, canActivate: [permisoGuard('vacaciones.colectiva.generar')] },
      { path: 'vacaciones/colectivas/aprobacion', component: ColectivasVacacionesComponent, data: { modo: 'aprobar' }, canActivate: [permisoGuard('vacaciones.colectiva.aprobar')] },
      { path: 'mis-permisos', component: MisPermisosComponent },
      { path: 'marcar', component: MarcarPaginaComponent },
      { path: 'mi-asistencia', component: MiAsistenciaComponent },
      { path: 'mis-solicitudes-asistencia', component: MisSolicitudesAsistenciaComponent, canActivate: [permisoGuard('asistencia.marcar')] },
      // Supervision de asistencia: la API filtra por alcance (jefatura = su equipo, RH = institucion) y responde 403/409.
      { path: 'asistencia/equipo', component: EquipoAsistenciaComponent, canActivate: [permisoGuard('asistencia.ver')] },
      { path: 'asistencia/solicitudes', component: BandejaAsistenciaComponent, canActivate: [permisoGuard('asistencia.ver')] },
      { path: 'parametrizacion/jornadas', component: JornadasComponent, canActivate: [permisoGuard('asistencia.configurar')] },
      { path: 'mis-incapacidades', component: MisIncapacidadesComponent },
      { path: 'mis-constancias', component: MisConstanciasComponent },
      { path: 'mis-constancias-oficiales', component: MisConstanciasOficialesComponent },
      { path: 'constancias/oficiales', component: BandejaConstanciasOficialesComponent, canActivate: [permisoGuard('constancias.emitir')] },
      { path: 'mis-notificaciones', component: MisNotificacionesComponent },
      // Sin guard de permiso: los aprobadores designados por unidad no tienen permisos.aprobar; la API filtra y responde 403 (igual que vacaciones/bandeja).
      { path: 'permisos/bandeja', component: BandejaPermisosComponent },
      { path: 'mis-datos', component: MisDatosComponent },
      // Sin guard de permiso: la API autoriza (actualizacion.aprobar) y responde 403.
      { path: 'actualizaciones/bandeja', component: BandejaActualizacionesComponent },
      { path: 'permisos/configuracion', component: ConfiguracionPermisosComponent, canActivate: [permisoGuard('permisos.configurar')] },
      { path: 'incapacidades/configuracion', component: ConfiguracionIncapacidadesComponent, canActivate: [permisoGuard('incapacidades.configurar')] },
      // Flujo de acciones de personal: solo autenticado; la API filtra por persona/poblacion/aprobador.
      { path: 'acciones-personal/proponer', component: ProponerAccionComponent },
      { path: 'acciones-personal/bandeja', component: BandejaAccionesComponent },
      { path: 'acciones-personal/seguimiento', component: SeguimientoAccionesComponent },
      { path: 'acciones-personal/configuracion/aprobacion', component: ConfiguracionTiposAprobacionComponent, canActivate: [permisoGuard('acciones-personal.configurar')] },
      { path: 'acciones-personal/configuracion/tipos', component: ConfiguracionTiposAccionComponent, canActivate: [permisoGuard('acciones-personal.configurar')] },
      // Horas extra: solicitar/bandeja/seguimiento sin guard (la API filtra por poblacion/aprobador); reporte y config por permiso.
      { path: 'horas-extra/solicitar', component: SolicitarHorasExtraComponent },
      { path: 'horas-extra/bandeja', component: BandejaHorasExtraComponent },
      { path: 'horas-extra/mis-solicitudes', component: MisSolicitudesHorasExtraComponent },
      { path: 'horas-extra/reporte', component: ReporteHorasExtraComponent, canActivate: [permisoGuard('horas-extra.ver')] },
      { path: 'horas-extra/configuracion', component: ConfigHorasExtraComponent, canActivate: [permisoGuard('horas-extra.configurar')] },
      { path: 'mi-equipo', component: MiEquipoComponent, canActivate: [permisoGuard('personas.ver')] },
      { path: 'mi-equipo/pendientes', component: PendientesEquipoComponent, canActivate: [permisoGuard('personas.ver')] },
      { path: 'plazas', component: PlazasTableroComponent, canActivate: [permisoGuard('plazas.ver')] },
      { path: 'plazas/lista', component: PlazasListaComponent, canActivate: [permisoGuard('plazas.ver')] },
      { path: 'plazas/nueva', component: PlazaFormComponent, canActivate: [permisoGuard('plazas.gestionar')] },
      { path: 'plazas/:id', component: PlazaDetalleComponent, canActivate: [permisoGuard('plazas.ver')] },
      { path: 'reportes', component: TableroComponent, canActivate: [permisoGuard('reportes.ver')] },
      { path: 'instituciones', component: InstitucionesComponent, canActivate: [adminPlataformaGuard] },
      // Planillas: modulo activo (solo lo activa la plataforma) y permiso reservado planilla.ver; la API exige ambos.
      { path: 'planillas', loadComponent: () => import('@features/planillas/planillas').then((m) => m.PlanillasComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      // Normativa nacional: solo la plataforma (no depende de los modulos de una institucion).
      { path: 'planillas/normativa', loadComponent: () => import('@features/planillas/normativa').then((m) => m.NormativaComponent), canActivate: [adminPlataformaGuard] },
      { path: 'planillas/configuracion', loadComponent: () => import('@features/planillas/configuracion').then((m) => m.ConfiguracionPlanillaComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.configurar')] },
      { path: 'planillas/parametros', loadComponent: () => import('@features/planillas/parametros').then((m) => m.ParametrosComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/conceptos', loadComponent: () => import('@features/planillas/conceptos').then((m) => m.ConceptosComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/pluses', loadComponent: () => import('@features/planillas/pluses').then((m) => m.PlusesComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/escalas', loadComponent: () => import('@features/planillas/escalas').then((m) => m.EscalasComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.configurar', 'planilla.revisar')] },
      { path: 'planillas/escalas/:id', loadComponent: () => import('@features/planillas/escala-detalle').then((m) => m.EscalaDetalleComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.configurar', 'planilla.revisar')] },
      { path: 'planillas/periodos', loadComponent: () => import('@features/planillas/periodos').then((m) => m.PeriodosComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/personas', loadComponent: () => import('@features/planillas/personas').then((m) => m.PersonasPlanillaComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/novedades', loadComponent: () => import('@features/planillas/novedades').then((m) => m.NovedadesComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/precalculo', loadComponent: () => import('@features/planillas/precalculo').then((m) => m.PrecalculoComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/precalculo/resultados/:id', loadComponent: () => import('@features/planillas/resultado-persona').then((m) => m.ResultadoPersonaComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/personas/:id/rebajos', loadComponent: () => import('@features/planillas/rebajos-persona').then((m) => m.RebajosPersonaComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/rebajos/lotes', loadComponent: () => import('@features/planillas/lotes-rebajos').then((m) => m.LotesRebajosComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/datos-faltantes', loadComponent: () => import('@features/planillas/datos-faltantes').then((m) => m.DatosFaltantesComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.ver')] },
      { path: 'planillas/revision', loadComponent: () => import('@features/planillas/revision').then((m) => m.RevisionPlanillaComponent), canActivate: [moduloGuard('planillas'), permisoGuard('planilla.revisar')] },
      // Autoservicio: cada persona ve solo lo suyo; basta el modulo activo.
      { path: 'mi-planilla', loadComponent: () => import('@features/planillas/mi-planilla').then((m) => m.MiPlanillaComponent), canActivate: [moduloGuard('planillas')] },
      // Accesos: la custodia no es un permiso (ser custodia no da acceso a planilla): la API valida la custodia vigente.
      { path: 'planillas/accesos', loadComponent: () => import('@features/planillas/accesos').then((m) => m.AccesosPlanillaComponent), canActivate: [moduloGuard('planillas')] },
    ],
  },
  { path: '**', redirectTo: '' },
];
