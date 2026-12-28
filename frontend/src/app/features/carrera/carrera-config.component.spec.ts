import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CarreraConfigComponent } from './carrera-config.component';
import { environment } from '@env/environment';

const api = `${environment.apiBase}/carrera`;

describe('CarreraConfig', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('config_exige_regimen_al_activar', async () => {
    const f = TestBed.createComponent(CarreraConfigComponent);
    await f.whenStable();
    http.expectOne(`${api}/parametros`).flush({ modoActivacion: 'Inactivo', regimen: null, tipoAprobacionId: null, diasAviso: [90, 30],
      fechaCorteLey9635: '2018-12-04', mesesValidezSalarioReferencia: 12 });
    http.expectOne(`${api}/reglas`).flush([]);
    http.expectOne(`${api}/parametros/cadenas`).flush([]);
    http.expectOne(`${api}/valor-punto`).flush([]);
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    f.detectChanges();
    const host = f.nativeElement as HTMLElement;
    const modo = host.querySelector<HTMLSelectElement>('#cp-modo')!;
    modo.value = 'Completo';
    modo.dispatchEvent(new Event('change'));
    await f.whenStable();
    f.detectChanges();
    host.querySelector<HTMLFormElement>('form[name="parametros"]')!.dispatchEvent(new Event('submit'));
    await f.whenStable();
    f.detectChanges();
    http.expectNone(`${api}/parametros`);
    expect(host.textContent).toContain('r\u00e9gimen');
  });
});
