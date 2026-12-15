import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { BrandingSettings } from '../core/api/branding.api';
import { useCentre } from '../testing/centre';
import { type } from '../testing/test-helpers';
import { isReadable } from '../core/branding';
import { BrandingEditorComponent, colourPresets } from './branding-editor';

const settings: BrandingSettings = {
  primaryColor: null,
  layout: 1,
  density: 1,
  loginStyle: 1,
  receiptFooter: null,
  hasLogo: false,
  hasLoginImage: false,
  advancedEnabled: false,
  effective: { logoVersion: null, loginImageVersion: null },
};

const centre = {
  slug: 'alnoor',
  name: 'سنتر النور',
  currency: 'EGP',
  primaryHostName: null,
  features: [],
};

describe('BrandingEditorComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(
    value: BrandingSettings = settings,
    centreId: number | null = null,
  ): Promise<ComponentFixture<BrandingEditorComponent>> {
    const fixture = TestBed.createComponent(BrandingEditorComponent);
    if (centreId !== null) {
      fixture.componentRef.setInput('centreId', centreId);
      fixture.componentRef.setInput('name', 'سنتر المستقبل');
    }
    fixture.detectChanges();
    http
      .expectOne(centreId === null ? '/api/branding' : `/api/platform/centres/${centreId}/branding`)
      .flush(value);
    await fixture.whenStable();
    return fixture;
  }

  const el = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;
  const button = (fixture: ComponentFixture<unknown>, text: string) =>
    Array.from(el(fixture).querySelectorAll('button')).find((b) => b.textContent!.trim() === text);
  const radio = (fixture: ComponentFixture<unknown>, name: string, index: number) =>
    el(fixture).querySelectorAll<HTMLInputElement>(`input[name="${name}"]`)[index];
  const pick = (box: HTMLInputElement) => {
    box.checked = true;
    box.dispatchEvent(new Event('change'));
  };
  const chooseFile = (box: HTMLInputElement, file: File) => {
    Object.defineProperty(box, 'files', { value: [file], configurable: true });
    box.dispatchEvent(new Event('change'));
  };

  it('previews the colour as it is picked and warns when it is hard to read', async () => {
    const fixture = await render();
    const preview = el(fixture).querySelector<HTMLElement>('.branding-preview')!;
    expect(preview.textContent).toContain('سنتر النور');
    expect(preview.style.getPropertyValue('--preview-accent')).toBe('#1f5fae');
    expect(button(fixture, 'اللون الافتراضي')!.disabled).toBe(true);

    type(el(fixture).querySelector<HTMLInputElement>('#brand-color')!, '#FFD54F');
    await fixture.whenStable();
    expect(preview.style.getPropertyValue('--preview-accent')).toBe('#ffd54f');
    expect(preview.style.getPropertyValue('--preview-text')).toBe('#111827');
    expect(el(fixture).querySelector('[role=alert]')!.textContent).toBeTruthy();

    type(el(fixture).querySelector<HTMLInputElement>('#brand-color')!, '#7a1f5c');
    await fixture.whenStable();
    expect(preview.style.getPropertyValue('--preview-text')).toBe('#ffffff');
    expect(el(fixture).querySelector('[role=alert]')).toBeNull();
  });

  it('keeps the advanced choices closed when the feature is off', async () => {
    const fixture = await render();
    expect(radio(fixture, 'layout', 1).disabled).toBe(true);
    expect(radio(fixture, 'login-style', 2).disabled).toBe(true);
    expect(radio(fixture, 'login-style', 1).disabled).toBe(false);
    expect(el(fixture).querySelector('#brand-login-image')).toBeNull();
    expect(el(fixture).textContent).toContain('تخصيص الشكل المتقدم');
  });

  it('opens them with the feature, the picture style only once a picture is uploaded', async () => {
    const fixture = await render({ ...settings, advancedEnabled: true });
    expect(radio(fixture, 'layout', 1).disabled).toBe(false);
    expect(radio(fixture, 'login-style', 2).disabled).toBe(true);
    expect(el(fixture).querySelector('#brand-login-image')).not.toBeNull();
  });

  it('saves the choices, then reloads the centre so the new look applies', async () => {
    const fixture = await render({ ...settings, advancedEnabled: true });
    type(el(fixture).querySelector<HTMLInputElement>('#brand-color')!, '#7A1F5C');
    pick(radio(fixture, 'density', 1));
    pick(radio(fixture, 'layout', 1));
    pick(radio(fixture, 'login-style', 1));
    type(el(fixture).querySelector<HTMLInputElement>('#brand-footer')!, '  شكرًا لثقتكم  ');
    button(fixture, 'حفظ الشكل')!.click();

    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding');
    expect(put.request.body).toEqual({
      primaryColor: '#7a1f5c',
      layout: 2,
      density: 2,
      loginStyle: 2,
      receiptFooter: 'شكرًا لثقتكم',
    });
    put.flush({
      ...settings,
      advancedEnabled: true,
      primaryColor: '#7a1f5c',
      layout: 2,
      density: 2,
      loginStyle: 2,
      receiptFooter: 'شكرًا لثقتكم',
    });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
    expect(el(fixture).querySelector('[role=status]')!.textContent).toContain('تم حفظ الشكل');
  });

  it('sends an empty footer and the default colour as nothing', async () => {
    const fixture = await render({ ...settings, primaryColor: '#7a1f5c', receiptFooter: 'قديم' });
    button(fixture, 'اللون الافتراضي')!.click();
    type(el(fixture).querySelector<HTMLInputElement>('#brand-footer')!, '   ');
    button(fixture, 'حفظ الشكل')!.click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding');
    expect(put.request.body).toMatchObject({ primaryColor: null, receiptFooter: null });
    put.flush(settings);
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
  });

  it('shows the server’s reasons next to the fields', async () => {
    const fixture = await render();
    button(fixture, 'حفظ الشكل')!.click();
    http
      .expectOne((r) => r.method === 'PUT' && r.url === '/api/branding')
      .flush({ errors: { layout: ['not_in_plan'] } }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    expect(el(fixture).querySelector('app-field-errors')).not.toBeNull();
    expect(el(fixture).textContent).not.toContain('تم حفظ الشكل');
    expect(button(fixture, 'حفظ الشكل')!.disabled).toBe(false);
  });

  it('uploads a logo and shows it, refusing files over the limit before sending', async () => {
    const fixture = await render();
    const box = el(fixture).querySelector<HTMLInputElement>('#brand-logo')!;

    chooseFile(box, new File([new Uint8Array(200 * 1024 + 1)], 'big.png', { type: 'image/png' }));
    await fixture.whenStable();
    expect(el(fixture).querySelector('fieldset [role=alert]')).not.toBeNull();

    const file = new File([new Uint8Array(10)], 'logo.png', { type: 'image/png' });
    chooseFile(box, file);
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding/logo');
    expect((put.request.body as FormData).get('file')).toBe(file);
    put.flush({
      ...settings,
      hasLogo: true,
      effective: { logoVersion: 3, loginImageVersion: null },
    });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();

    expect(el(fixture).querySelector('fieldset [role=alert]')).toBeNull();
    const logos = Array.from(el(fixture).querySelectorAll<HTMLImageElement>('img.logo'));
    expect(logos.map((l) => l.getAttribute('src'))).toEqual([
      '/api/centre/logo?v=3',
      '/api/centre/logo?v=3',
    ]);

    button(fixture, 'حذف الشعار')!.click();
    http.expectOne((r) => r.method === 'DELETE' && r.url === '/api/branding/logo').flush(settings);
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
    expect(el(fixture).querySelector('img.logo')).toBeNull();
  });

  it('works on any centre from the platform site without reloading this site’s centre', async () => {
    const fixture = await render(
      { ...settings, hasLogo: true, effective: { logoVersion: 2, loginImageVersion: null } },
      5,
    );
    expect(el(fixture).querySelector('.branding-preview')!.textContent).toContain('سنتر المستقبل');
    expect(el(fixture).querySelector('img.logo')!.getAttribute('src')).toBe(
      '/api/platform/centres/5/branding/logo?v=2',
    );
    button(fixture, 'حفظ الشكل')!.click();
    http
      .expectOne((r) => r.method === 'PUT' && r.url === '/api/platform/centres/5/branding')
      .flush(settings);
    await fixture.whenStable();
  });

  it('offers ready colours that all pass the contrast rule, with the default first', () => {
    expect(colourPresets[0].color).toBeNull();
    for (const preset of colourPresets.slice(1)) {
      expect(isReadable(preset.color!)).toBe(true);
    }
  });

  it('picks a ready colour, marks it, and notes the change until it is saved', async () => {
    const fixture = await render();
    const swatches = Array.from(el(fixture).querySelectorAll<HTMLButtonElement>('button.swatch'));
    expect(swatches.map((b) => b.getAttribute('aria-pressed'))[0]).toBe('true');
    expect(el(fixture).textContent).not.toContain('توجد تغييرات لم تُحفظ بعد');

    swatches[1].click();
    await fixture.whenStable();
    const preview = el(fixture).querySelector<HTMLElement>('.branding-preview')!;
    expect(preview.style.getPropertyValue('--preview-accent')).toBe(colourPresets[1].color);
    expect(swatches[1].getAttribute('aria-pressed')).toBe('true');
    expect(swatches[0].getAttribute('aria-pressed')).toBe('false');
    expect(el(fixture).textContent).toContain('توجد تغييرات لم تُحفظ بعد');

    button(fixture, 'حفظ الشكل')!.click();
    http
      .expectOne((r) => r.method === 'PUT' && r.url === '/api/branding')
      .flush({ ...settings, primaryColor: colourPresets[1].color });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
    expect(el(fixture).textContent).not.toContain('توجد تغييرات لم تُحفظ بعد');
  });

  it('previews the dark screen with the lighter shade the server will use', async () => {
    const fixture = await render({ ...settings, primaryColor: '#1f5fae' });
    button(fixture, 'غامق')!.click();
    await fixture.whenStable();
    const preview = el(fixture).querySelector<HTMLElement>('.branding-preview')!;
    expect(preview.dataset['scheme']).toBe('dark');
    expect(preview.style.getPropertyValue('--preview-accent')).toBe('#5787c2');
    expect(preview.style.getPropertyValue('--preview-text')).toBe('#0b1220');
  });

  it('previews the chosen menu and spacing in the app, and the login page when its style changes', async () => {
    const fixture = await render({ ...settings, advancedEnabled: true });
    const app = () => el(fixture).querySelector('.mock-app')!;
    expect(app().classList).not.toContain('top');
    pick(radio(fixture, 'layout', 1));
    pick(radio(fixture, 'density', 1));
    await fixture.whenStable();
    expect(app().classList).toContain('top');
    expect(app().classList).toContain('compact');
    expect(app().querySelector('.brand-mark')!.textContent).toBe('ن');

    pick(radio(fixture, 'login-style', 1));
    await fixture.whenStable();
    expect(el(fixture).querySelector('.mock-app')).toBeNull();
    expect(el(fixture).querySelector('.mock-login')!.getAttribute('data-style')).toBe('2');

    button(fixture, 'التطبيق')!.click();
    await fixture.whenStable();
    expect(el(fixture).querySelector('.mock-app')).not.toBeNull();
  });

  it('shows the uploaded login picture in the picture style preview', async () => {
    const fixture = await render({
      ...settings,
      advancedEnabled: true,
      hasLoginImage: true,
      loginStyle: 3,
      effective: { logoVersion: null, loginImageVersion: 4 },
    });
    button(fixture, 'صفحة الدخول')!.click();
    await fixture.whenStable();
    expect(el(fixture).querySelector('img.mock-picture')!.getAttribute('src')).toBe(
      '/api/centre/login-image?v=4',
    );
  });

  it('opens the file box from a labelled button', async () => {
    const fixture = await render({ ...settings, advancedEnabled: true });
    const logo = el(fixture).querySelector<HTMLLabelElement>('label[for="brand-logo"]')!;
    expect(logo.textContent!.trim()).toBe('اختيار شعار');
    expect(el(fixture).querySelector('label[for="brand-login-image"]')).not.toBeNull();
  });
});
