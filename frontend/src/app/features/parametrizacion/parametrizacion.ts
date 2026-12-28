import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Marca, ParametrizacionApi, Terminologia } from '@core/api/parametrizacion.api';
import { mensajeAccion } from '@core/api/errores-api';
import { TemaService } from '@core/tema/tema.service';
import { ShellService } from '@shared/layout/shell.service';
import { ModoStepUp, StepUpService } from '@shared/step-up/step-up.service';

type Pestana = 'term' | 'marca' | 'mod' | 'aprob';

const HEX = /^#[0-9a-fA-F]{6}$/;
const PLANILLAS = 'planillas';

/** Parametrizacion de la institucion: terminologia, marca y modulos (solo admin de institucion). */
@Component({
  selector: 'g360-parametrizacion',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './parametrizacion.html',
})
export class ParametrizacionComponent implements OnInit {
  private readonly api = inject(ParametrizacionApi);
  private readonly tema = inject(TemaService);
  private readonly shell = inject(ShellService);
  private readonly stepUp = inject(StepUpService);

  protected readonly pestanas: { id: Pestana; texto: string }[] = [
    { id: 'term', texto: 'Terminolog\u00eda' },
    { id: 'marca', texto: 'Marca' },
    { id: 'mod', texto: 'M\u00f3dulos' },
    { id: 'aprob', texto: 'Aprobaciones' },
  ];

  /** Claves de la terminologia que la UI edita; las demas claves del API se conservan al guardar. */
  protected readonly terminos = [
    { clave: 'persona', texto: 'Persona' },
    { clave: 'vinculo', texto: 'V\u00ednculo' },
    { clave: 'unidad', texto: 'Unidad' },
    { clave: 'cargo', texto: 'Cargo' },
  ];

  protected readonly catalogoModulos = [
    { clave: 'expediente', texto: 'Expediente', nota: 'N\u00facleo' },
    { clave: 'personas', texto: 'Personas', nota: 'N\u00facleo' },
    { clave: 'documental', texto: 'Documental', nota: '' },
    { clave: 'vacaciones', texto: 'Vacaciones', nota: '' },
    { clave: 'autoservicio', texto: 'Autoservicio', nota: '' },
    { clave: 'flujos', texto: 'Flujos', nota: '' },
    { clave: 'reportes', texto: 'Reportes', nota: '' },
    { clave: 'ia', texto: 'IA asistida', nota: 'Desactivable' },
  ];

  private readonly nucleo = ['expediente', 'personas'];

  protected readonly pestana = signal<Pestana>('term');
  protected readonly terminologia = signal<Terminologia>({});
  protected readonly marca = signal<Marca>({});
  protected readonly modulos = signal<string[]>([]);
  protected readonly modoStepUp = signal<ModoStepUp>('Clave');
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Parametrizaci\u00f3n']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const [t, m, mod] = await Promise.all([this.api.terminologia(), this.api.marca(), this.api.modulos()]);
      this.terminologia.set(t ?? {});
      this.marca.set(m ?? {});
      this.modulos.set(Array.isArray(mod) ? mod : []);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver la parametrizaci\u00f3n'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected elegir(p: Pestana): void {
    this.pestana.set(p);
    this.error.set('');
    this.exito.set('');
    if (p === 'aprob') void this.cargarStepUp();
  }

  protected termino(clave: string): string { return this.terminologia()[clave] ?? ''; }

  protected editarTermino(clave: string, valor: string): void {
    this.terminologia.update((t) => ({ ...t, [clave]: valor }));
  }

  protected color(clave: 'colorPrimario' | 'colorSecundario'): string {
    const v = this.marca()[clave];
    return typeof v === 'string' ? v : '';
  }

  protected editarColor(clave: 'colorPrimario' | 'colorSecundario', valor: string): void {
    this.marca.update((m) => ({ ...m, [clave]: valor }));
  }

  protected validoHex(v: string): boolean { return HEX.test(v); }

  protected activo(clave: string): boolean { return this.nucleo.includes(clave) || this.modulos().includes(clave); }

  protected esNucleo(clave: string): boolean { return this.nucleo.includes(clave); }

  /** Planillas solo lo activa la plataforma (con custodias): aqui se muestra en solo lectura y se conserva al guardar. */
  protected planillasActivo(): boolean { return this.modulos().includes(PLANILLAS); }

  protected alternarModulo(clave: string, encendido: boolean): void {
    if (clave === PLANILLAS) return;
    this.modulos.update((m) => (encendido ? (m.includes(clave) ? m : [...m, clave]) : m.filter((x) => x !== clave)));
  }

  protected guardarTerminologia(): Promise<void> {
    // Solo claves con texto; las vacias se omiten.
    const limpia: Terminologia = {};
    for (const [k, v] of Object.entries(this.terminologia())) if (typeof v === 'string' && v.trim()) limpia[k] = v.trim();
    return this.guardar(async () => {
      this.terminologia.set(await this.api.guardarTerminologia(limpia));
    }, 'Terminolog\u00eda guardada.');
  }

  protected guardarMarca(): Promise<void> {
    const p = this.color('colorPrimario').trim();
    const s = this.color('colorSecundario').trim();
    for (const [v, nombre] of [[p, 'primario'], [s, 'secundario']] as const) {
      if (v && !HEX.test(v)) {
        this.exito.set('');
        this.error.set(`El color ${nombre} debe tener el formato #RRGGBB.`);
        return Promise.resolve();
      }
    }
    const cuerpo: Marca = { ...this.marca() };
    if (p) cuerpo.colorPrimario = p; else delete cuerpo.colorPrimario;
    if (s) cuerpo.colorSecundario = s; else delete cuerpo.colorSecundario;
    return this.guardar(async () => {
      const guardada = await this.api.guardarMarca(cuerpo);
      this.marca.set(guardada ?? cuerpo);
      this.tema.aplicarMarca(this.color('colorPrimario'), this.color('colorSecundario'));
    }, 'Marca guardada. Los colores ya se reflejan en la aplicaci\u00f3n.');
  }

  protected guardarModulos(): Promise<void> {
    return this.guardar(async () => {
      // modulos() trae la lista leida del API: planillas (que esta pantalla no cambia) se reenvia tal como vino.
      const todos = [...new Set([...this.nucleo, ...this.modulos()])];
      this.modulos.set(await this.api.guardarModulos(todos));
    }, 'M\u00f3dulos guardados.');
  }

  private async cargarStepUp(): Promise<void> {
    try {
      this.modoStepUp.set(await this.stepUp.modo(true));
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver la parametrizaci\u00f3n'));
    }
  }

  protected guardarStepUp(): Promise<void> {
    return this.guardar(async () => {
      this.modoStepUp.set(await this.stepUp.guardarModo(this.modoStepUp()));
    }, 'Verificaci\u00f3n de aprobadores guardada.');
  }

  private async guardar(accion: () => Promise<void>, ok: string): Promise<void> {
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await accion();
      this.exito.set(ok);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'modificar la parametrizaci\u00f3n'));
    } finally {
      this.enviando.set(false);
    }
  }
}
