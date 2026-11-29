import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Institucion, ParametrizacionApi, TipoInstitucion } from '@core/api/parametrizacion.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';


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
