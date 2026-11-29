import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { SeguridadComponent } from './seguridad';

describe('Seguridad', () => {
  it('Seguridad_muestra_proximamente', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const f = TestBed.createComponent(SeguridadComponent);
    await f.whenStable();
    const txt = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(txt).toContain('Pr\u00f3ximamente');
    expect(txt).toContain('bit\u00e1cora');
    // no consulta ningun endpoint inexistente
    TestBed.inject(HttpTestingController).verify();
  });
});
