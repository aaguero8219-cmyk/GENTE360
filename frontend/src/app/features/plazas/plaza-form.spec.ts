import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PlazaFormComponent } from './plaza-form';
import { PlazasApi } from '@core/api/plazas.api';

async function abrir() {
  const crear = vi.fn(async (_dto: unknown) => ({ id: 9 }));
  TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: PlazasApi, useValue: { crear } }] });
  const f = TestBed.createComponent(PlazaFormComponent);
  await f.whenStable();
  f.detectChanges();
  return { f, el: f.nativeElement as HTMLElement, crear };
}

function llenar(el: HTMLElement, id: string, valor: string) {
  const i = el.querySelector(`#${id}`) as HTMLInputElement;
  i.value = valor;
  i.dispatchEvent(new Event('input'));
}

describe('PlazaForm', () => {
  it('valida los obligatorios antes de llamar a crear', async () => {
    const { f, el, crear } = await abrir();
    (el.querySelector('button[type="submit"]') as HTMLButtonElement).click();
    f.detectChanges();
    expect(crear).not.toHaveBeenCalled();
    const alerta = el.querySelector('[role="alert"]')?.textContent ?? '';
    expect(alerta).toContain('n\u00famero');
    expect(alerta).toContain('clase');
    expect(alerta).toContain('justificaci\u00f3n');
  });

  it('con los datos completos llama a crear', async () => {
    const { f, el, crear } = await abrir();
    llenar(el, 'numero', 'P-100');
    llenar(el, 'clase', 'Profesional 1');
    llenar(el, 'jornada', 'Completa');
    llenar(el, 'justificacion', 'Plaza nueva');
    f.detectChanges();
    (el.querySelector('button[type="submit"]') as HTMLButtonElement).click();
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    expect(crear).toHaveBeenCalledTimes(1);
    const dto = crear.mock.calls[0][0] as Record<string, unknown>;
    expect(dto['numero']).toBe('P-100');
    expect(dto['condicion']).toBe('Propiedad');
  });
});
