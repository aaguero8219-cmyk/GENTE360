import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RetornoFirmaComponent } from './retorno-firma';

describe('RetornoFirma', () => {
  it('muestra que la firma se procesara', async () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const f = TestBed.createComponent(RetornoFirmaComponent);
    await f.whenStable();
    const t = (f.nativeElement as HTMLElement).textContent!;
    expect(t).toContain('Firma enviada');
    expect(t).toContain('se procesar\u00e1');
  });
});
