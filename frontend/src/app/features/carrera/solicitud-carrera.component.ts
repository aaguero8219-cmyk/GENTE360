import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { mensajeAccion } from '@core/api/errores-api';
import { AutoservicioApi } from '@core/api/autoservicio.api';
import { ShellService } from '@shared/layout/shell.service';
import { AtestadoSolicitado, CarreraService, SolicitudCreada } from './carrera.service';
import { fechaCR } from './formato';

interface OpcionAtestado { clave: string; tipo: AtestadoSolicitado['tipo']; id: number; nombre: string; detalle: string; elegible: boolean; motivo: string }

const iso = (d: Date): string => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

/** Proxima fecha limite semestral (30-jun / 31-dic) y dias que faltan desde hoy. */
export function proximaFechaLimite(hoy: Date): { fecha: string; dias: number } {
  const a = hoy.getFullYear();
  const dia = new Date(a, hoy.getMonth(), hoy.getDate());
  const candidatas = [new Date(a, 5, 30), new Date(a, 11, 31), new Date(a + 1, 5, 30)];
  const limite = candidatas.find((c) => c.getTime() >= dia.getTime())!;
  return { fecha: iso(limite), dias: Math.round((limite.getTime() - dia.getTime()) / 86400000) };
}

/** Solicitud de reconocimiento de carrera desde Mi expediente (HU-CAR-10): solo atestados verificados y sin reconocimiento previo. */
@Component({
  selector: 'g360-solicitud-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './solicitud-carrera.component.html',
  styleUrl: './solicitud-carrera.component.scss',
})
export class SolicitudCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly expediente = inject(AutoservicioApi);
  private readonly shell = inject(ShellService);

  protected readonly opciones = signal<OpcionAtestado[]>([]);
  protected readonly elegidos = signal<ReadonlySet<string>>(new Set());
  protected readonly tipo = signal('Ajuste');
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly sinPersona = signal(false);
  protected readonly creada = signal<SolicitudCreada | null>(null);
  protected readonly fecha = fechaCR;

  /** Aviso solo si faltan 15 dias o menos al 30-jun / 31-dic. */
  protected readonly limite = computed(() => { const l = proximaFechaLimite(new Date()); return l.dias <= 15 ? l : null; });
  protected readonly puedeEnviar = computed(() => this.elegidos().size > 0 && !this.enviando());

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi expediente', 'Solicitud de carrera profesional']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const mi = await this.api.miCarrera();
      // Regla del servidor (ExisteReconocimientoLocalAsync): cualquier reconocimiento de origen Local, en cualquier estado (incluso cerrado/historico).
      const reconocidos = new Set(mi.lineaTiempo.filter((l) => l.origen === 'Local' && l.atestadoTipo && l.atestadoId != null).map((l) => `${l.atestadoTipo}:${l.atestadoId}`));
      // Autoservicio: /personas/{id}/atestados exige personas.ver, que una persona funcionaria no tiene.
      const a = await this.expediente.misAtestados();
      const opc: OpcionAtestado[] = [];
      const evaluar = (tipo: AtestadoSolicitado['tipo'], x: { id: number; estadoVerificacion: string; fechaReconocimiento?: string | null }, nombre: string, detalle: string) => {
        const clave = `${tipo}:${x.id}`;
        const verificado = x.estadoVerificacion === 'Verificado';
        const reconocido = reconocidos.has(clave) || !!x.fechaReconocimiento;
        opc.push({ clave, tipo, id: x.id, nombre, detalle, elegible: verificado && !reconocido,
          motivo: !verificado ? 'Pendiente de verificaci\u00f3n' : reconocido ? 'Ya reconocido' : '' });
      };
      for (const g of a.grados) evaluar('GradoAcademico', g, g.titulo || g.carrera, g.carrera);
      for (const c of a.capacitaciones) evaluar('Capacitacion', c, c.nombre, `${c.horas} h`);
      this.opciones.set(opc);
    } catch (e) {
      if (typeof e === 'object' && e && 'status' in e && (e as { status: number }).status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar sus atestados'));
    } finally { this.cargando.set(false); }
  }

  protected alternar(clave: string, marcado: boolean): void {
    const s = new Set(this.elegidos());
    if (marcado) s.add(clave); else s.delete(clave);
    this.elegidos.set(s);
  }

  protected async enviar(): Promise<void> {
    if (!this.puedeEnviar()) return;
    this.enviando.set(true);
    this.error.set('');
    try {
      const sel = this.opciones().filter((o) => this.elegidos().has(o.clave)).map((o) => ({ tipo: o.tipo, id: o.id }));
      this.creada.set(await this.api.crearSolicitud(this.tipo(), sel));
    } catch (e) { this.error.set(mensajeAccion(e, 'presentar la solicitud')); } finally { this.enviando.set(false); }
  }
}
