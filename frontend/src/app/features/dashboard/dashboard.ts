import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PersonasApi } from '@core/api/personas.api';
import { ShellService } from '@shared/layout/shell.service';

interface Kpi { clave: string; texto: string; estado: string; valor: number | null; cargando: boolean }

/** Tablero minimo: conteos reales de personas por estado; el resto, proximamente. */
@Component({
  selector: 'g360-dashboard',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  templateUrl: './dashboard.html',
})
export class DashboardComponent implements OnInit {
  private readonly api = inject(PersonasApi);
  private readonly shell = inject(ShellService);

  protected readonly kpis = signal<Kpi[]>([
    { clave: 'activas', texto: 'Personas activas', estado: 'Activo', valor: null, cargando: true },
    { clave: 'pasivas', texto: 'Personas pasivas', estado: 'Pasivo', valor: null, cargando: true },
    { clave: 'preingreso', texto: 'En preingreso', estado: 'Preingreso', valor: null, cargando: true },
  ]);

  protected readonly proximos: string[] = [
    'Atestados pendientes de revisi\u00f3n',
    'Solicitudes de vacaciones',
    'Verificaci\u00f3n documental',
    'Flujos y bandeja de aprobaciones',
    'Reportes e indicadores',
  ];

  ngOnInit(): void {
    this.shell.migas.set(['Trabajo', 'Inicio']);
    for (const k of this.kpis()) void this.cargar(k.clave, k.estado);
  }

  private async cargar(clave: string, estado: string): Promise<void> {
    let valor: number | null = null;
    try {
      valor = (await this.api.listar({ estado, tamano: 1 })).total;
    } catch {
      valor = null;
    }
    this.kpis.update((ks) => ks.map((k) => (k.clave === clave ? { ...k, valor, cargando: false } : k)));
  }
}
