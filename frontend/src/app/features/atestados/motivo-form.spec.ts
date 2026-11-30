import { TestBed } from '@angular/core/testing';
import { MotivoFormComponent } from './motivo-form';

describe('MotivoForm', () => {
  function crear() {
    const f = TestBed.createComponent(MotivoFormComponent);
    const motivos: string[] = [];
    let cancelados = 0;
    f.componentInstance.confirmado.subscribe(m => motivos.push(m));
    f.componentInstance.cancelado.subscribe(() => cancelados++);
    return { f, motivos, cancelados: () => cancelados };
  }
  const enviar = (el: HTMLElement) => el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
  async function poner(f: { whenStable(): Promise<unknown>; nativeElement: unknown }, v: string) {
    const ta = (f.nativeElement as HTMLElement).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = v;
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
  }

  it('Exige_motivo', async () => {
    const { f, motivos } = crear();
    await f.whenStable();
    enviar(f.nativeElement);
    await f.whenStable();
    expect(motivos).toEqual([]);
    expect((f.nativeElement as HTMLElement).textContent).toContain('El motivo es obligatorio');
  });

  it('Rechaza_mas_de_1000_caracteres', async () => {
    const { f, motivos } = crear();
    await f.whenStable();
    await poner(f, 'x'.repeat(1001));
    enviar(f.nativeElement);
    await f.whenStable();
    expect(motivos).toEqual([]);
    expect((f.nativeElement as HTMLElement).textContent).toContain('1000 caracteres');
  });

  it('Emite_el_motivo_recortado', async () => {
    const { f, motivos } = crear();
    await f.whenStable();
    await poner(f, '  Documento ilegible  ');
    enviar(f.nativeElement);
    expect(motivos).toEqual(['Documento ilegible']);
  });

  it('Cancelar_emite_cancelado', async () => {
    const { f, cancelados } = crear();
    await f.whenStable();
    (f.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('button[type="button"]')!.click();
    expect(cancelados()).toBe(1);
  });
});
