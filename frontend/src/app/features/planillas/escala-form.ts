import { ChangeDetectionStrategy, Component, OnInit, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ArmadoEscala, TipoAumento } from '@core/api/planillas.api';

/** Convierte lo escrito a numero (acepta coma decimal); null si esta vacio, NaN si no es un numero. */
function numero(s: string): number | null {
  const t = s.trim().replace(',', '.');
  return t === '' ? null : Number(t);
}

/**
 * Formulario de la escala: fecha de aplicacion, salario global y aumentos profesional / no profesional. Lo usan armar
 * (lista) y editar (detalle, solo en borrador). Valida lo que la API tambien valida, antes de enviar.
 */
@Component({
  selector: 'g360-escala-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './escala-form.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}`],
})
export class EscalaFormComponent implements OnInit {
  readonly valor = input<ArmadoEscala | null>(null);
  readonly hayProfesionales = input(true);
  readonly enviando = input(false);
  readonly etiqueta = input('Armar escala');
  readonly guardar = output<ArmadoEscala>();
  readonly cancelar = output<void>();

  protected readonly fecha = signal('');
  protected readonly global = signal(false);
  protected readonly tipoProf = signal<TipoAumento | ''>('');
  protected readonly valProf = signal('');
  protected readonly tipoNo = signal<TipoAumento | ''>('');
  protected readonly valNo = signal('');
  protected readonly resolucion = signal('');
  protected readonly observacion = signal('');
  protected readonly errores = signal<Record<string, string>>({});

  /** Los dos aumentos son distintos pero ninguna categoria esta marcada como profesional: el aumento profesional no aplicaria a nadie. */
  protected readonly avisoProfesional = computed(() =>
    !this.hayProfesionales() && (this.tipoProf() !== this.tipoNo() || numero(this.valProf()) !== numero(this.valNo())));

  ngOnInit(): void {
    const v = this.valor();
    if (!v) return;
    this.fecha.set(v.fechaAplicacion ?? '');
    this.global.set(v.aplicaSalarioGlobal);
    this.tipoProf.set(v.tipoProfesional ?? '');
    this.valProf.set(v.valorProfesional === null ? '' : String(v.valorProfesional));
    this.tipoNo.set(v.tipoNoProfesional ?? '');
    this.valNo.set(v.valorNoProfesional === null ? '' : String(v.valorNoProfesional));
    this.resolucion.set(v.resolucion ?? '');
    this.observacion.set(v.observacion ?? '');
  }

  private validar(k: 'prof' | 'no', e: Record<string, string>): void {
    const tipo = k === 'prof' ? this.tipoProf() : this.tipoNo();
    const v = numero(k === 'prof' ? this.valProf() : this.valNo());
    const campo = k === 'prof' ? 'valProf' : 'valNo';
    if (v !== null && Number.isNaN(v)) e[campo] = 'Escriba un n\u00famero.';
    else if (v !== null && v < 0) e[campo] = 'Los aumentos no pueden ser negativos.';
    else if (v !== null && v === 0 && this.global()) e[campo] = 'Con salario global el aumento no puede ser cero.';
    else if (v !== null && !tipo) e[campo] = 'Elija si el aumento es un monto o un porcentaje.';
  }

  protected enviar(): void {
    const e: Record<string, string> = {};
    this.validar('prof', e);
    this.validar('no', e);
    this.errores.set(e);
    if (Object.keys(e).length > 0) return;
    const vp = numero(this.valProf());
    const vn = numero(this.valNo());
    this.guardar.emit({
      fechaAplicacion: this.fecha() || null, aplicaSalarioGlobal: this.global(),
      tipoProfesional: vp === null ? null : (this.tipoProf() || null), valorProfesional: vp,
      tipoNoProfesional: vn === null ? null : (this.tipoNo() || null), valorNoProfesional: vn,
      resolucion: this.resolucion().trim() || null, observacion: this.observacion().trim() || null,
    });
  }

  protected err(k: string): string { return this.errores()[k] ?? ''; }
}
