import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';

/**
 * Pagina a la que RUBRICA devuelve el navegador tras firmar (ruta publica, fuera del cascaron: no hay token).
 * La firma se procesa en segundo plano por el webhook de RUBRICA; aqui solo se informa.
 */
@Component({
  selector: 'g360-retorno-firma',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <main class="card card-pad" style="max-width:520px;margin:64px auto;padding:28px;text-align:center">
      <h1>Firma enviada</h1>
      <p id="mensaje-firma">Su firma fue enviada y se procesar\u00e1 en unos instantes. Puede cerrar esta ventana.</p>
      <a class="btn btn-sec" routerLink="/"><span>Ir a GENTE360</span></a>
    </main>
  `,
})
export class RetornoFirmaComponent {}
