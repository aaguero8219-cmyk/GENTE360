import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Institucion, ParametrizacionApi, TipoInstitucion } from '@core/api/parametrizacion.api';
import { PlanillasApi } from '@core/api/planillas.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';

const CORREO = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** Modulos activos de una institucion a partir de su ModulosJson (lista JSON); vacio si no se puede leer. */
function modulosDe(i: Institucion): string[] {
  try {
    const v: unknown = JSON.parse(i.modulosJson ?? '[]');
    return Array.isArray(v) ? v.map(String) : [];
  } catch { return []; }
}


/** Alta y listado de instituciones. Solo admin de plataforma. */
@Component({
  selector: 'g360-instituciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './instituciones.html',
})
export class InstitucionesComponent implements OnInit {
  private readonly api = inject(ParametrizacionApi);
  private readonly shell = inject(ShellService);

  protected readonly nombre = signal('');
  protected readonly tipo = signal<TipoInstitucion>('Publico');
  protected readonly codigo = signal('');
  protected readonly paquete = signal('');
  protected readonly paquetes = [
    { valor: 'cr-sector-publico', texto: 'Sector P\u00fablico' },
    { valor: 'cr-sector-privado', texto: 'Sector Privado' },
    { valor: 'cr-servicio-civil', texto: 'Servicio Civil' },
  ];

  protected readonly items = signal<Institucion[]>([]);
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly creada = signal<Institucion | null>(null);

  ngOnInit(): void {
    this.shell.migas.set(['Plataforma', 'Instituciones']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.items.set(await this.api.instituciones());
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver las instituciones'));
    } finally {
      this.cargando.set(false);
    }
  }

  // ---- Modulo de planillas: lo activa la plataforma designando dos personas custodias (correos de la institucion).
  private readonly planillasApi = inject(PlanillasApi);
  protected readonly gestionando = signal<Institucion | null>(null);
  protected readonly custodio1 = signal('');
  protected readonly custodio2 = signal('');
  /** Motivo por campo (1 o 2): el 422 de la API trae {correo, motivo} y se muestra junto al correo que fallo. */
  protected readonly errCustodio = signal<Record<number, string>>({});
  protected readonly errPlanillas = signal('');
  protected readonly okPlanillas = signal('');
  protected readonly enviandoPlanillas = signal(false);

  protected planillasActivo(i: Institucion): boolean { return modulosDe(i).includes('planillas'); }

  protected gestionarPlanillas(i: Institucion): void {
    this.gestionando.set(this.gestionando()?.id === i.id ? null : i);
    this.custodio1.set('');
    this.custodio2.set('');
    this.errCustodio.set({});
    this.errPlanillas.set('');
    this.okPlanillas.set('');
  }

  protected cerrarPlanillas(): void { this.gestionando.set(null); }

  /** Activa (o redesigna las custodias si ya esta activo) con dos correos distintos. */
  protected async activarPlanillas(): Promise<void> {
    const i = this.gestionando();
    if (!i) return;
    const correos = [this.custodio1().trim(), this.custodio2().trim()];
    const err: Record<number, string> = {};
    correos.forEach((c, k) => { if (!CORREO.test(c)) err[k + 1] = 'Escriba un correo v\u00e1lido.'; });
    this.errCustodio.set(err);
    this.errPlanillas.set('');
    this.okPlanillas.set('');
    if (Object.keys(err).length) {
      this.errPlanillas.set('Indique los correos de las dos personas custodias.');
      return;
    }
    if (correos[0].toLowerCase() === correos[1].toLowerCase()) {
      this.errCustodio.set({ 2: 'Debe ser otra persona.' });
      this.errPlanillas.set('Los dos correos deben ser distintos: se designan dos personas custodias diferentes.');
      return;
    }
    await this.enviarPlanillas(i, true, correos);
  }

  protected desactivarPlanillas(): Promise<void> {
    const i = this.gestionando();
    if (!i) return Promise.resolve();
    this.errCustodio.set({});
    return this.enviarPlanillas(i, false, []);
  }

  private async enviarPlanillas(i: Institucion, activo: boolean, correos: string[]): Promise<void> {
    this.enviandoPlanillas.set(true);
    this.errPlanillas.set('');
    try {
      await this.planillasApi.activarModulo(i.id, activo, correos);
      this.okPlanillas.set(activo
        ? `Planillas activo en ${i.nombre}. Las personas custodias confirman los accesos.`
        : `Planillas desactivado en ${i.nombre}. Los datos, custodias y accesos se conservan.`);
      await this.cargar();
      this.gestionando.set(this.items().find((x) => x.id === i.id) ?? null);
    } catch (e) {
      const c = e instanceof HttpErrorResponse && e.status === 422 && e.error && typeof e.error === 'object'
        ? (e.error as { correo?: unknown; motivo?: unknown }) : null;
      if (c && typeof c.motivo === 'string') {
        // El correo vuelve normalizado (minusculas): se ubica el campo comparando sin mayusculas.
        const correo = String(c.correo ?? '').toLowerCase();
        const k = correos.findIndex((x) => x.toLowerCase() === correo);
        if (k >= 0) {
          this.errCustodio.set({ [k + 1]: c.motivo });
          this.errPlanillas.set('Revise la persona custodia indicada.');
        } else {
          // El correo no coincide con ningun campo: se informa en general para no senalar a la persona equivocada.
          this.errCustodio.set({});
          this.errPlanillas.set(c.motivo);
        }
      } else {
        this.errPlanillas.set(mensajeAccion(e, 'activar m\u00f3dulos'));
      }
    } finally {
      this.enviandoPlanillas.set(false);
    }
  }

  protected async crear(): Promise<void> {
    this.error.set('');
    this.creada.set(null);
    const nombre = this.nombre().trim();
    if (!nombre) {
      this.error.set('El nombre es obligatorio.');
      return;
    }
    if (!this.paquete()) {
      this.error.set('Elija el paquete normativo.');
      return;
    }
    const alta = { nombre, tipo: this.tipo(), paqueteNormativo: this.paquete() };
    const cod = this.codigo().trim();
    this.enviando.set(true);
    try {
      const r = await this.api.crearInstitucion(cod ? { ...alta, codigo: cod } : alta);
      this.creada.set(r);
      this.nombre.set('');
      this.codigo.set('');
      this.paquete.set('');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'crear instituciones'));
    } finally {
      this.enviando.set(false);
    }
  }
}
