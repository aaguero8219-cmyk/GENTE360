import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AltaTipoIncapacidad, IncapacidadesApi, TipoIncapacidad } from '@core/api/incapacidades.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

interface FormTipo extends AltaTipoIncapacidad { id: number | null }
type CampoNumero = 'porcentajeSubsidio' | 'diasComplemento';

const NUEVO = (): FormTipo => ({
  id: null, nombre: '', codigo: '', emisora: 'CCSS', porcentajeSubsidio: null, diasComplemento: null,
  cuentaAntiguedad: true, activo: true,
});

/** Configuracion de tipos de incapacidad. Todo exige incapacidades.configurar. */
@Component({
  selector: 'g360-config-incapacidades',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './configuracion-incapacidades.html',
})
export class ConfiguracionIncapacidadesComponent implements OnInit {
  private readonly api = inject(IncapacidadesApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly tipos = signal<TipoIncapacidad[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly form = signal<FormTipo | null>(null);
  private peticion = 0;

  protected puedeEditar(): boolean { return this.auth.tienePermiso('incapacidades.configurar'); }

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Configuraci\u00f3n de incapacidades']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    try {
      const r = await this.api.tipos();
      if (id === this.peticion) this.tipos.set(r);
    } catch (e) {
      if (id === this.peticion) this.error.set(mensajeAccion(e, 'ver los tipos de incapacidad'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }

  protected nuevo(): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set(NUEVO());
  }

  protected editar(t: TipoIncapacidad): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set({ ...t });
  }

  protected cancelar(): void { this.form.set(null); }

  protected cambiar<K extends keyof FormTipo>(campo: K, valor: FormTipo[K]): void {
    this.form.update((f) => (f ? { ...f, [campo]: valor } : f));
  }

  /** Vacio = sin valor (null); texto no numerico tambien queda null. */
  protected cambiarNumero(campo: CampoNumero, v: unknown): void {
    const s = String(v ?? '').trim();
    const n = Number(s);
    this.cambiar(campo, s === '' || !Number.isFinite(n) ? null : n);
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar() || this.enviando()) return;
    const nombre = f.nombre.trim();
    const codigo = f.codigo.trim();
    if (!nombre || !codigo) { this.error.set('El nombre y el c\u00f3digo son obligatorios.'); return; }
    if (f.porcentajeSubsidio !== null && (f.porcentajeSubsidio < 0 || f.porcentajeSubsidio > 100)) {
      this.error.set('El porcentaje de subsidio debe estar entre 0 y 100.'); return;
    }
    if (f.diasComplemento !== null && (f.diasComplemento < 0 || !Number.isInteger(f.diasComplemento))) {
      this.error.set('Los d\u00edas de complemento deben ser un entero mayor o igual a 0.'); return;
    }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const a: AltaTipoIncapacidad = {
        nombre, codigo, emisora: f.emisora, porcentajeSubsidio: f.porcentajeSubsidio,
        diasComplemento: f.diasComplemento, cuentaAntiguedad: f.cuentaAntiguedad, activo: f.activo,
      };
      await (f.id === null ? this.api.crearTipo(a) : this.api.actualizarTipo(f.id, a));
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar tipo de incapacidad'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async desactivar(t: TipoIncapacidad): Promise<void> {
    if (!this.puedeEditar() || this.enviando() || !confirm(`\u00bfDesactivar \u00ab${t.nombre}\u00bb?`)) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const { id, ...resto } = t;
      await this.api.actualizarTipo(id, { ...resto, activo: false });
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'desactivar tipo de incapacidad'));
    } finally {
      this.enviando.set(false);
    }
  }
}
