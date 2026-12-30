import { ChangeDetectionStrategy, Component, OnInit, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

interface Opcion { ruta: string; titulo: string; texto: string; permiso?: string }

/**
 * Entrada del modulo de planillas (Inc 28, cimientos). Solo llega aqui quien tiene el modulo activo y planilla.ver
 * (moduloGuard + permisoGuard; la API exige lo mismo). Ofrece las pantallas que el permiso de cada persona habilita.
 */
@Component({
  selector: 'g360-planillas',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <div class="ph">
      <div>
        <h1>Planillas</h1>
        <div class="sub">Personas, calendario y configuraci\u00f3n de la planilla de la instituci\u00f3n</div>
      </div>
    </div>
    <div class="grid g3" style="gap:14px">
      @for (o of opciones(); track o.ruta) {
        <a class="card" [routerLink]="o.ruta" style="text-decoration:none;color:inherit">
          <div class="card-pad"><b>{{ o.titulo }}</b><div class="muted" style="font-size:12.5px;margin-top:4px">{{ o.texto }}</div></div>
        </a>
      }
    </div>
    <div class="nota n-in" style="margin-top:16px">Las funciones de c\u00e1lculo se habilitar\u00e1n en las pr\u00f3ximas entregas.</div>
  `,
})
export class PlanillasComponent implements OnInit {
  private readonly shell = inject(ShellService);
  private readonly auth = inject(Autorizacion);

  private readonly todas: Opcion[] = [
    { ruta: '/planillas/personas', titulo: 'Personas', texto: 'Esquema salarial, cuenta y cr\u00e9ditos de cada persona.', permiso: 'planilla.ver' },
    { ruta: '/planillas/revision', titulo: 'Por revisar', texto: 'Solicitudes que otra persona propuso.', permiso: 'planilla.revisar' },
    { ruta: '/planillas/novedades', titulo: 'Novedades', texto: 'Las que llegan de Gente 360 y las registradas a mano.', permiso: 'planilla.ver' },
    { ruta: '/planillas/datos-faltantes', titulo: 'Datos faltantes', texto: 'Lo que hay que completar antes de calcular.', permiso: 'planilla.ver' },
    { ruta: '/planillas/periodos', titulo: 'Calendario de pagos', texto: 'Periodos, cortes de novedades y fechas de pago.', permiso: 'planilla.ver' },
    { ruta: '/planillas/configuracion', titulo: 'Configuraci\u00f3n', texto: 'Tipo de instituci\u00f3n, aguinaldo, frecuencia y pendientes.', permiso: 'planilla.configurar' },
    { ruta: '/planillas/parametros', titulo: 'Par\u00e1metros', texto: 'Excepciones de la instituci\u00f3n a los valores nacionales.', permiso: 'planilla.ver' },
    { ruta: '/planillas/conceptos', titulo: 'Conceptos', texto: 'Pagos, rebajos y cargas, con sus versiones.', permiso: 'planilla.ver' },
    { ruta: '/planillas/pluses', titulo: 'Pluses salariales', texto: 'Tipos de plus y su tabla de estructura.', permiso: 'planilla.ver' },
    { ruta: '/planillas/accesos', titulo: 'Accesos', texto: 'Para las personas custodias: confirmar o suspender accesos.' },
  ];

  protected readonly opciones = computed(() => this.todas.filter((o) => !o.permiso || this.auth.tienePermiso(o.permiso)));

  ngOnInit(): void {
    this.shell.migas.set(['Planillas']);
  }
}
