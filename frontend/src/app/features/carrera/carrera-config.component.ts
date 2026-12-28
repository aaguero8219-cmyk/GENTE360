import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CadenaDisponible, CarreraService, ReglaAlta, ReglaCarrera, ValorPunto } from './carrera.service';
import { colonesCR, fechaCR, numeroCR } from './formato';

type Seccion = 'parametros' | 'reglas' | 'valor';
const REGIMENES = [
  { v: 'AutoridadPresupuestaria', t: 'Autoridad Presupuestaria' },
  { v: 'ServicioCivil', t: 'Servicio Civil' },
  { v: 'ReglamentoPropio', t: 'Reglamento propio' },
];
const MODOS = [
  { v: 'Inactivo', t: 'Inactivo' },
  { v: 'SoloHistorico', t: 'Solo hist\u00f3rico (migraci\u00f3n y consulta)' },
  { v: 'Completo', t: 'Completo' },
];

/** [ngModel] sobre type=number emite number (o null al limpiar); sobre texto, string. */
type Val = string | number | null;
const num = (v: Val | undefined): number | null => (v == null || String(v).trim() === '' ? null : Number(v));
const txt = (v: Val | undefined): string => (v == null ? '' : String(v)).trim();
interface FormRegla { regimen: string; tipoAtestado: Val; puntosPorUnidad: Val; horasPorPunto: Val; maxPuntosPorActividad: Val; topeTotalCapacitacion: Val; aniosVigencia: Val; norma: Val; vigenteDesde: string; vigenteHasta: string }
const esEnteroPositivo = (n: number): boolean => Number.isInteger(n) && n > 0;

/** Configuracion de Carrera Profesional (carrera.configurar): parametros y activacion, reglas de puntaje y valor del punto. */
@Component({
  selector: 'g360-carrera-config',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './carrera-config.component.html',
})
export class CarreraConfigComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly regimenes = REGIMENES;
  protected readonly modos = MODOS;
  protected readonly seccion = signal<Seccion>('parametros');
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;
  protected readonly colones = colonesCR;

  // Parametros
  protected readonly modo = signal('Inactivo');
  protected readonly regimen = signal('');
  protected readonly tipoAprobacionId = signal<Val>('');
  protected readonly diasAviso = signal('90, 60, 30');
  protected readonly fechaCorte = signal('');
  protected readonly mesesValidez = signal<Val>('12');
  protected readonly plazoDevolucion = signal<Val>('10');
  protected readonly conservarRecibo = signal(true);
  protected readonly cadenas = signal<CadenaDisponible[]>([]);
  protected readonly cadena = computed(() => this.cadenas().find((c) => String(c.id) === String(this.tipoAprobacionId())));

  // Reglas
  protected readonly reglas = signal<ReglaCarrera[]>([]);
  protected readonly reglaId = signal<number | null>(null);
  protected readonly reglaAbierta = signal(false);
  protected readonly r = signal<FormRegla>({ regimen: 'ServicioCivil', tipoAtestado: '', puntosPorUnidad: '', horasPorPunto: '', maxPuntosPorActividad: '',
    topeTotalCapacitacion: '', aniosVigencia: '0', norma: '', vigenteDesde: '', vigenteHasta: '' });

  // Valor del punto
  protected readonly valores = signal<ValorPunto[]>([]);
  protected readonly vpMonto = signal<Val>('');
  protected readonly vpResolucion = signal('');
  protected readonly vpDesde = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Carrera profesional']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const [p, rs, vs, cs] = await Promise.all([this.api.parametros(), this.api.reglas(), this.api.valoresPunto(), this.api.cadenas()]);
      this.cadenas.set(cs);
      this.plazoDevolucion.set(String(p.plazoDevolucionDias ?? 10));
      this.conservarRecibo.set(p.conservarReciboEnDevolucion ?? true);
      this.modo.set(p.modoActivacion);
      this.regimen.set(p.regimen ?? '');
      this.tipoAprobacionId.set(p.tipoAprobacionId == null ? '' : String(p.tipoAprobacionId));
      this.diasAviso.set(p.diasAviso.join(', '));
      this.fechaCorte.set(p.fechaCorteLey9635?.slice(0, 10) ?? '');
      this.mesesValidez.set(String(p.mesesValidezSalarioReferencia));
      this.reglas.set(rs);
      this.valores.set(vs);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver la configuraci\u00f3n de carrera profesional'));
    }
  }

  protected elegir(s: Seccion): void { this.seccion.set(s); this.error.set(''); this.exito.set(''); }

  protected campoRegla(k: keyof FormRegla, v: Val): void { this.r.update((x) => ({ ...x, [k]: v })); }

  protected async guardarParametros(): Promise<void> {
    this.error.set('');
    this.exito.set('');
    // Activar (modo Completo) exige definir el regimen: se bloquea antes de llamar a la API.
    if (this.modo() === 'Completo' && !this.regimen()) {
      this.error.set('Para activar el m\u00f3dulo en modo Completo debe definir el r\u00e9gimen.');
      return;
    }
    const partes = this.diasAviso().split(',').map((s) => s.trim()).filter((s) => s !== '');
    const invalidas = partes.filter((s) => !esEnteroPositivo(Number(s)));
    if (invalidas.length) {
      this.error.set('D\u00edas de aviso inv\u00e1lidos: ' + invalidas.join(', ') + '. Use enteros positivos separados por coma.');
      return;
    }
    const dias = partes.map(Number);
    if (dias.length === 0) { this.error.set('Indique al menos un d\u00eda de aviso (n\u00fameros enteros positivos separados por coma).'); return; }
    const plazo = num(this.plazoDevolucion());
    if (plazo === null || !esEnteroPositivo(plazo) || plazo > 90) { this.error.set('El plazo para corregir una solicitud devuelta debe ser un n\u00famero entero de 1 a 90 d\u00edas.'); return; }
    this.enviando.set(true);
    try {
      await this.api.guardarParametros({
        modoActivacion: this.modo(), regimen: this.regimen() || null, tipoAprobacionId: num(this.tipoAprobacionId()), diasAviso: dias,
        fechaCorteLey9635: this.fechaCorte() || null, mesesValidezSalarioReferencia: num(this.mesesValidez()),
        plazoDevolucionDias: plazo, conservarReciboEnDevolucion: this.conservarRecibo(),
      });
      this.exito.set('Par\u00e1metros guardados.');
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar los par\u00e1metros'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected nuevaRegla(): void {
    this.reglaId.set(null);
    this.r.set({ regimen: this.regimen() || 'ServicioCivil', tipoAtestado: '', puntosPorUnidad: '', horasPorPunto: '', maxPuntosPorActividad: '',
      topeTotalCapacitacion: '', aniosVigencia: '0', norma: '', vigenteDesde: '', vigenteHasta: '' });
    this.reglaAbierta.set(true);
  }

  protected editarRegla(x: ReglaCarrera): void {
    const t = (n: number | null) => (n == null ? '' : String(n));
    this.reglaId.set(x.id);
    this.r.set({ regimen: x.regimen, tipoAtestado: x.tipoAtestado, puntosPorUnidad: t(x.puntosPorUnidad), horasPorPunto: t(x.horasPorPunto),
      maxPuntosPorActividad: t(x.maxPuntosPorActividad), topeTotalCapacitacion: t(x.topeTotalCapacitacion), aniosVigencia: String(x.aniosVigencia),
      norma: x.norma, vigenteDesde: x.vigenteDesde.slice(0, 10), vigenteHasta: x.vigenteHasta?.slice(0, 10) ?? '' });
    this.reglaAbierta.set(true);
  }

  protected async guardarRegla(): Promise<void> {
    this.error.set('');
    this.exito.set('');
    const f = this.r();
    if (!txt(f.tipoAtestado) || !txt(f.norma) || !f.vigenteDesde) {
      this.error.set('Tipo de atestado, norma y fecha de inicio de vigencia son obligatorios.');
      return;
    }
    const alta: ReglaAlta = {
      regimen: f.regimen, tipoAtestado: txt(f.tipoAtestado), puntosPorUnidad: num(f.puntosPorUnidad), horasPorPunto: num(f.horasPorPunto),
      maxPuntosPorActividad: num(f.maxPuntosPorActividad), topeTotalCapacitacion: num(f.topeTotalCapacitacion),
      aniosVigencia: Number(f.aniosVigencia) || 0, norma: txt(f.norma), vigenteDesde: f.vigenteDesde, vigenteHasta: f.vigenteHasta || null,
    };
    this.enviando.set(true);
    try {
      const id = this.reglaId();
      if (id === null) await this.api.crearRegla(alta); else await this.api.editarRegla(id, alta);
      this.reglas.set(await this.api.reglas());
      this.reglaAbierta.set(false);
      this.exito.set('Regla guardada.');
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar la regla'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async guardarValor(): Promise<void> {
    this.error.set('');
    this.exito.set('');
    const monto = num(this.vpMonto());
    if (!monto || monto <= 0 || !this.vpResolucion().trim() || !this.vpDesde()) {
      this.error.set('Monto (mayor que cero), resoluci\u00f3n y fecha de inicio son obligatorios.');
      return;
    }
    this.enviando.set(true);
    try {
      await this.api.crearValorPunto({ monto, resolucion: this.vpResolucion().trim(), vigenteDesde: this.vpDesde() });
      this.valores.set(await this.api.valoresPunto());
      this.vpMonto.set(''); this.vpResolucion.set(''); this.vpDesde.set('');
      this.exito.set('Valor del punto registrado.');
    } catch (e) {
      this.error.set(mensajeAccion(e, 'registrar el valor del punto'));
    } finally {
      this.enviando.set(false);
    }
  }
}


