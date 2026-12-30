import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ClasificacionApi } from '@core/api/clasificacion.api';
import { ArmadoEscala, EscalaResumen, PlanillasApi } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { EscalaFormComponent } from './escala-form';
import { fechaCr, mensajePlanillas } from './cifras';

/** Texto del estado de una escala (no solo color). */
export function textoEscala(estado: string): string {
  return estado === 'PorAprobar' ? 'Por aprobar' : estado;
}

/** Clase visual del estado de la escala; acompana al texto, nunca lo reemplaza. */
export function claseEscala(estado: string): string {
  return estado === 'Aprobada' ? 'b-ok' : estado === 'Borrador' || estado === 'PorAprobar' ? 'b-av' : 'b-gris';
}

/** Escalas salariales: lista y armado (planilla.configurar). Ver exige planilla.configurar o planilla.revisar. */
@Component({
  selector: 'g360-planillas-escalas',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, EscalaFormComponent],
  templateUrl: './escalas.html',
})
export class EscalasComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly clasificacion = inject(ClasificacionApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);
  private readonly router = inject(Router);

  protected readonly items = signal<EscalaResumen[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly errorForm = signal('');
  protected readonly armando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly hayProfesionales = signal(true);

  protected readonly estado = textoEscala;
  protected readonly clase = claseEscala;
  protected readonly fecha = fechaCr;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Escala salarial']);
    void this.cargar();
  }

  protected puedeConfigurar(): boolean { return this.auth.tienePermiso('planilla.configurar'); }

  private async cargar(): Promise<void> {
    try {
      this.items.set(await this.api.escalas());
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver las escalas salariales'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected async armar(): Promise<void> {
    if (!this.puedeConfigurar()) return;
    this.errorForm.set('');
    this.armando.set(true);
    try {
      const cats = await this.clasificacion.categorias();
      this.hayProfesionales.set(cats.some((c) => c.activo && c.profesional));
    } catch {
      this.hayProfesionales.set(true); // sin dato no se avisa: la API sigue validando
    }
  }

  protected async guardar(d: ArmadoEscala): Promise<void> {
    if (!this.puedeConfigurar()) return;
    this.errorForm.set('');
    this.enviando.set(true);
    try {
      const nueva = await this.api.armarEscala(d);
      await this.router.navigate(['/planillas/escalas', nueva.id]);
    } catch (e) {
      this.errorForm.set(mensajePlanillas(e, 'armar la escala salarial'));
    } finally {
      this.enviando.set(false);
    }
  }
}
