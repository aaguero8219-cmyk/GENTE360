import { TestBed, ComponentFixture } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ShellComponent } from './shell';

describe('ShellComponent', () => {
  const matchMediaOriginal = window.matchMedia;
  afterEach(() => {
    vi.restoreAllMocks();
    Object.defineProperty(window, 'matchMedia', { configurable: true, writable: true, value: matchMediaOriginal });
    document.body.className = '';
  });
  let fixture: ComponentFixture<ShellComponent>;
  let el: HTMLElement;

  beforeEach(async () => {
    localStorage.clear();
    document.body.className = '';
    await TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([])],
    }).compileComponents();
    fixture = TestBed.createComponent(ShellComponent);
    el = fixture.nativeElement;
    await fixture.whenStable();
  });

  function movil(si: boolean) {
    Object.defineProperty(window, 'matchMedia', { configurable: true, writable: true, value: (q: string) => ({ matches: si, media: q, addEventListener() {}, removeEventListener() {} }) as unknown as MediaQueryList });
  }

  it('renderiza sidebar, topbar, main con router-outlet y pie', () => {
    expect(el.querySelector('aside.side')).not.toBeNull();
    expect(el.querySelector('header.top')).not.toBeNull();
    expect(el.querySelector('main.main router-outlet')).not.toBeNull();
    expect(el.querySelector('footer.foot')).not.toBeNull();
  });

  it('a <=1024 el boton hamburguesa abre el cajon (menu-open) y el velo lo cierra', async () => {
    movil(true);
    (el.querySelector('.burg') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(document.body.classList.contains('menu-open')).toBe(true);
    (el.querySelector('.side-ov') as HTMLElement).click();
    await fixture.whenStable();
    expect(document.body.classList.contains('menu-open')).toBe(false);
  });

  it('en escritorio el toggle compacta el menu (menu-mini)', async () => {
    movil(false);
    (el.querySelector('.burg') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(document.body.classList.contains('menu-mini')).toBe(true);
    expect(document.body.classList.contains('menu-open')).toBe(false);
  });

  it('el panel de tema abre y cambiar una preferencia aplica la clase', async () => {
    const panel = el.querySelector('.tema-panel') as HTMLElement;
    expect(panel.classList.contains('open')).toBe(false);
    (el.querySelector('.tema-fab') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(panel.classList.contains('open')).toBe(true);
    (el.querySelector('#tpModo button[data-modo="oscuro"]') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(document.body.classList.contains('oscuro')).toBe(true);
    expect(el.querySelector('#tpModo button[data-modo="oscuro"]')!.classList.contains('on')).toBe(true);
  });
});
