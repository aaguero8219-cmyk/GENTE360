import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CarreraService } from '@features/carrera/carrera.service';
import { ChecklistItem, CondicionDiscapacidad, DocumentoIngresoMeta } from '@core/api/expediente.api';
import { TIPOS_DISCAPACIDAD, TIPOS_DOCUMENTO_INGRESO, textoCatalogo } from '@core/api/personas.api';
import { AntiguedadMe, AutoservicioApi, MiPersona } from '@core/api/autoservicio.api';
import { mensajeAccion } from '@core/api/errores-api';
import { AtestadoBase, Atestados, DocumentoMeta, Nombramiento, TipoAtestado, tipoPlural } from '@core/api/expediente.api';
import { ShellService } from '@shared/layout/shell.service';
import { AtestadoFormComponent, EdicionAtestado } from '@features/atestados/atestado-form';
import { MovimientosPersonaComponent } from '@features/expediente/movimientos-persona';
import { PeriodosAnualidadesComponent } from '@features/expediente/periodos-anualidades';
import { MisRespaldosComponent } from './mis-respaldos';

interface FilaAtestado {
  clave: string; id: number; tipo: string; tipoTexto: string; titulo: string; emisor: string; fecha: string; estado: string;
  observacion?: string | null; valores: Record<string, string | boolean>;
}

const ESTADOS: Record<string, { texto: string; clase: string }> = {
  Pendiente: { texto: 'Pendiente', clase: 'b-av' },
  EnRevision: { texto: 'En revisi\u00f3n', clase: 'b-in' },
  Verificado: { texto: 'Verificado', clase: 'b-ok' },
  Rechazado: { texto: 'Rechazado', clase: 'b-er' },
  RequiereSubsanacion: { texto: 'Requiere subsanaci\u00f3n', clase: 'b-av' },
};

/** Valores del formulario de edicion a partir de la fila del API (las claves coinciden con el DTO). */
function valoresDe(x: object): Record<string, string | boolean> {
  const v: Record<string, string | boolean> = {};
  for (const [k, val] of Object.entries(x as Record<string, unknown>)) {
    if (val === null || val === undefined) continue;
    if (typeof val === 'boolean') v[k] = val;
    else if (typeof val === 'string') v[k] = /^[0-9]{4}-[0-9]{2}-[0-9]{2}T/.test(val) ? val.slice(0, 10) : val;
    else if (typeof val === 'number') v[k] = String(val);
  }
  const te = (x as { tipoExperiencia?: string }).tipoExperiencia;
  if (te) v['tipo'] = te;
  return v;
}

const recortar = (s: string): string | null => s.trim() || null;

/** Autoservicio: el expediente propio (datos, nombramientos, antiguedad, atestados y documentos). */
@Component({
  selector: 'g360-mi-expediente',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink, AtestadoFormComponent, MisRespaldosComponent, PeriodosAnualidadesComponent, MovimientosPersonaComponent],
  templateUrl: './mi-expediente.html',
})
export class MiExpedienteComponent implements OnInit {
  private readonly api = inject(AutoservicioApi);
  private readonly shell = inject(ShellService);
  protected readonly carrera = inject(CarreraService);

  protected readonly persona = signal<MiPersona | null>(null);
  protected readonly nombramientos = signal<Nombramiento[]>([]);
  protected readonly antiguedad = signal<AntiguedadMe | null>(null);
  protected readonly atestados = signal<Atestados | null>(null);
  protected readonly documentos = signal<DocumentoMeta[]>([]);
  protected readonly discapacidad = signal<CondicionDiscapacidad | null>(null);
  protected readonly tipoDiscapacidad = (v?: string | null) => textoCatalogo(TIPOS_DISCAPACIDAD, v);
  protected readonly documentosIngreso = signal<{ checklist: ChecklistItem[]; items: DocumentoIngresoMeta[] }>({ checklist: [], items: [] });
  protected readonly tipoIngreso = (v?: string | null) => textoCatalogo(TIPOS_DOCUMENTO_INGRESO, v);
  protected readonly errorIngreso = signal('');
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly vista = signal<'datos' | 'periodos' | 'movimientos'>('datos');
  protected readonly error = signal('');

  protected readonly correo = signal('');
  protected readonly telefono = signal('');
  protected readonly direccion = signal('');
  protected readonly guardando = signal(false);
  protected readonly errorContacto = signal('');
  protected readonly avisoContacto = signal('');

  protected readonly altaAbierta = signal(false);
  protected readonly edicion = signal<string | null>(null);
  /** Atestado con la seccion de respaldos abierta. */
  protected readonly respaldos = signal<string | null>(null);
  protected readonly enviando = signal(false);
  protected readonly avisoAtestado = signal('');
  protected readonly errorAtestado = signal('');
  protected readonly errorDocumento = signal('');

  protected readonly nombreCompleto = computed(() => {
    const p = this.persona();
    return p ? [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ') : '';
  });

  protected readonly filas = computed<FilaAtestado[]>(() => {
    const a = this.atestados();
    if (!a) return [];
    const f = (x: object, p: Pick<FilaAtestado, 'clave' | 'tipoTexto' | 'titulo' | 'emisor' | 'fecha'>): FilaAtestado => {
      const b = x as AtestadoBase;
      return { ...p, id: b.id, tipo: b.tipo, estado: b.estadoVerificacion, observacion: b.observacion, valores: valoresDe(x) };
    };
    return [
      ...a.grados.map(x => f(x, { clave: 'g' + x.id, titulo: x.titulo, tipoTexto: 'Grado', emisor: x.carrera, fecha: this.fecha(x.fechaObtencion) })),
      ...a.certificaciones.map(x => f(x, { clave: 'c' + x.id, titulo: x.nombre, tipoTexto: 'Certificaci\u00f3n', emisor: x.entidadEmisora, fecha: this.fecha(x.fechaEmision) })),
      ...a.capacitaciones.map(x => f(x, { clave: 'k' + x.id, titulo: x.nombre, tipoTexto: 'Capacitaci\u00f3n', emisor: x.entidadOrganizadora ?? '\u2014', fecha: this.fecha(x.fechaInicio) })),
      ...a.experiencias.map(x => f(x, { clave: 'e' + x.id, titulo: x.puesto, tipoTexto: 'Experiencia', emisor: x.empleador, fecha: this.fecha(x.fechaInicio) })),
      ...a.idiomas.map(x => f(x, { clave: 'i' + x.id, titulo: x.nombre + ' (' + x.nivel + ')', tipoTexto: 'Idioma', emisor: '\u2014', fecha: '\u2014' })),
    ];
  });

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi expediente']);
    void this.cargar();
  }

  protected fecha(iso?: string | null): string {
    if (!iso) return '\u2014';
    const [a, m, d] = iso.slice(0, 10).split('-');
    return `${d}/${m}/${a}`;
  }

  protected estado(e: string): { texto: string; clase: string } { return ESTADOS[e] ?? { texto: e, clase: 'b-gris' }; }

  protected tamano(b?: number | null): string {
    if (b == null) return '\u2014';
    return b < 1024 ? b + ' B' : b < 1048576 ? (b / 1024).toFixed(1) + ' KB' : (b / 1048576).toFixed(1) + ' MB';
  }

  protected edicionDe(a: FilaAtestado): EdicionAtestado {
    return { tipo: tipoPlural(a.tipo) as TipoAtestado, id: a.id, valores: a.valores };
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      const [p, n, a, at, d, dis, ing] = await Promise.all([
        this.api.miPersona(), this.api.misNombramientos(), this.api.miAntiguedad(), this.api.misAtestados(), this.api.misDocumentos(),
        this.api.miDiscapacidad().catch(() => null),
        this.api.misDocumentosIngreso().catch(() => ({ checklist: [] as ChecklistItem[], items: [] as DocumentoIngresoMeta[] })),
      ]);
      this.ponerPersona(p);
      this.nombramientos.set(n);
      this.antiguedad.set(a);
      this.atestados.set(at);
      this.documentos.set(d);
      this.discapacidad.set(dis);
      this.documentosIngreso.set(ing);
      this.sinPersona.set(false);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar su expediente'));
    } finally {
      this.cargando.set(false);
    }
  }

  private ponerPersona(p: MiPersona): void {
    this.persona.set(p);
    this.correo.set(p.correo ?? '');
    this.telefono.set(p.telefono ?? '');
    this.direccion.set(p.direccion ?? '');
  }

  protected async guardarContacto(): Promise<void> {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.errorContacto.set('');
    this.avisoContacto.set('');
    try {
      const p = await this.api.actualizarContacto({
        correo: recortar(this.correo()), telefono: recortar(this.telefono()), direccion: recortar(this.direccion()),
      });
      this.ponerPersona(p);
      this.avisoContacto.set('Contacto actualizado.');
    } catch (e) {
      this.errorContacto.set(mensajeAccion(e, 'actualizar sus datos de contacto'));
    } finally {
      this.guardando.set(false);
    }
  }

  private async recargarAtestados(aviso: string): Promise<void> {
    this.altaAbierta.set(false);
    this.edicion.set(null);
    this.avisoAtestado.set(aviso);
    try {
      this.atestados.set(await this.api.misAtestados());
    } catch (e) {
      this.errorAtestado.set(mensajeAccion(e, 'consultar sus atestados'));
    }
  }

  /** Tras registrar, abre los respaldos del atestado nuevo para que adjunte los archivos de una vez. */
  protected async alRegistrar(estado: string): Promise<void> {
    const previas = new Set(this.filas().map((f) => f.clave));
    await this.recargarAtestados('Atestado registrado.' + (estado ? ' Estado de verificaci\u00f3n: ' + estado + '.' : '') + ' Adjunte sus respaldos.');
    this.respaldos.set(this.filas().find((f) => !previas.has(f.clave))?.clave ?? null);
  }

  protected admiteRespaldo(a: FilaAtestado): boolean { return a.estado === 'Pendiente' || a.estado === 'RequiereSubsanacion'; }
  protected pideComprobante(a: FilaAtestado): boolean { return tipoPlural(a.tipo) === 'capacitaciones' && a.valores['financiamiento'] === 'Propio'; }

  protected alEditar(): Promise<void> {
    return this.recargarAtestados('Atestado actualizado. Para enviarlo a verificaci\u00f3n use Reenviar.');
  }

  protected async reenviar(a: FilaAtestado): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.errorAtestado.set('');
    try {
      await this.api.reenviarAtestado(a.tipo, a.id);
      await this.recargarAtestados('Atestado reenviado a verificaci\u00f3n.');
    } catch (e) {
      this.errorAtestado.set(mensajeAccion(e, 'reenviar atestados'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async descargar(d: DocumentoMeta): Promise<void> {
    this.errorDocumento.set('');
    try {
      await this.api.descargarDocumento(d.id, d.nombre);
    } catch (e) {
      this.errorDocumento.set(mensajeAccion(e, 'descargar el documento'));
    }
  }

  protected estadoIngreso(e: string): { texto: string; clase: string } {
    return e === 'vigente' ? { texto: 'Vigente', clase: 'b-ok' } : e === 'vencido' ? { texto: 'Vencido', clase: 'b-er' } : e === 'anulado' ? { texto: 'Anulado', clase: 'b-gris' } : { texto: 'Pendiente', clase: 'b-av' };
  }

  protected async descargarIngreso(d: DocumentoIngresoMeta): Promise<void> {
    this.errorIngreso.set('');
    try {
      await this.api.descargarDocumentoIngreso(d.id, this.tipoIngreso(d.tipo));
    } catch (e) {
      this.errorIngreso.set(mensajeAccion(e, 'descargar el documento'));
    }
  }
}
