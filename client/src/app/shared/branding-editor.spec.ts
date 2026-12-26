import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { BrandingSettings } from '../core/api/branding.api';
import { emptyTokens, isReadable } from '../core/branding';
import { ThemeService, themes } from '../core/theme.service';
import { useCentre } from '../testing/centre';
import { type } from '../testing/test-helpers';
import { AppIconDrawer } from '../core/app-icons';
import { BrandingEditorComponent, colourPresets } from './branding-editor';

const settings: BrandingSettings = {
  primaryColor: null,
  layout: 1,
  density: 1,
  loginStyle: 1,
  receiptFooter: null,
  hasLogo: false,
  hasLoginImage: false,
  // Already drawn; the tests about drawing them say otherwise.
  hasAppIcons: true,
  advancedEnabled: false,
  effective: { logoVersion: null, loginImageVersion: null },
  tokens: emptyTokens,
  themes: { allowed: themes.map((t) => t.id), default: 'tabler' },
  themeSwitcherEnabled: false,
  lookEnabled: true,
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
  const tabs = (fixture: ComponentFixture<unknown>) =>
    Array.from(el(fixture).querySelectorAll<HTMLButtonElement>('[role=tab]'));
  const openTab = async (fixture: ComponentFixture<unknown>, label: string) => {
    tabs(fixture)
      .find((t) => t.textContent!.includes(label))!
      .click();
    await fixture.whenStable();
  };
  const save = (fixture: ComponentFixture<unknown>) =>
    el(fixture).querySelector<HTMLButtonElement>('.save-row button')!;
  const preview = (fixture: ComponentFixture<unknown>) =>
    el(fixture).querySelector<HTMLElement>('.branding-preview')!;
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
  const slide = (box: HTMLInputElement, value: number) => {
    box.value = String(value);
    box.dispatchEvent(new Event('input'));
  };
  /** The ready theme's card, and in it the button that picks it. */
  const themeCard = (fixture: ComponentFixture<unknown>, id: string) =>
    el(fixture).querySelector<HTMLElement>(`.ready-theme[data-design="${id}"]`)!;
  const themeButton = (fixture: ComponentFixture<unknown>, id: string) =>
    themeCard(fixture, id).querySelector<HTMLButtonElement>('button.theme-option')!;
  const keepLook = (fixture: ComponentFixture<unknown>) =>
    el(fixture).querySelector<HTMLInputElement>('.keep-look input');

  it('opens on the ready themes, then the six tabs of the look, in one row', async () => {
    const own = await render();
    expect(tabs(own).map((t) => t.textContent!.trim())).toEqual([
      'الثيمات الجاهزة',
      'الألوان الأساسية',
      'ألوان النصوص والخلفيات',
      'الشعار',
      'الخطوط',
      'الشكل والحواف',
      'التخطيط والدخول',
    ]);
    expect(tabs(own)[0].getAttribute('aria-selected')).toBe('true');
    expect(el(own).querySelector('[role=tablist]')!.classList).toContain('branding-tabs');
    expect(el(own).querySelectorAll('.ready-theme').length).toBe(themes.length);

    const platform = await render(settings, 5);
    expect(tabs(platform)[0].textContent!.trim()).toBe('الثيمات الجاهزة');
    expect(tabs(platform).length).toBe(7);
  });

  it('lets a manager pick a theme, previewing it at once and applying it here on save', async () => {
    const theme = TestBed.inject(ThemeService);
    const forget = vi.spyOn(theme, 'forgetChoice');
    const fixture = await render();
    expect(themeButton(fixture, 'tabler').getAttribute('aria-pressed')).toBe('true');
    // Which themes are allowed is the platform's: no boxes or switch for a manager.
    expect(el(fixture).textContent).not.toContain('متاح للسنتر');
    expect(el(fixture).querySelector('input[role=switch]')).toBeNull();

    themeButton(fixture, 'shams').click();
    await fixture.whenStable();
    expect(themeButton(fixture, 'shams').getAttribute('aria-pressed')).toBe('true');
    expect(preview(fixture).dataset['theme']).toBe('shams');
    // Nothing of the centre's own to clear, so nothing to keep.
    expect(keepLook(fixture)).toBeNull();
    expect(save(fixture).textContent!.trim()).toBe('حفظ الثيمات الجاهزة');

    save(fixture).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding');
    expect(put.request.body).toEqual({ themes: { default: 'shams' } });
    put.flush({ ...settings, themes: { ...settings.themes, default: 'shams' } });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
    expect(forget).toHaveBeenCalled();
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
    expect(el(fixture).querySelector('[role=status]')!.textContent).toContain('تم الحفظ');
  });

  it('offers a manager only the themes the platform allows', async () => {
    const fixture = await render({
      ...settings,
      themes: { allowed: ['tabler', 'sneat'], default: 'tabler' },
    });
    expect(themeButton(fixture, 'sneat').disabled).toBe(false);
    expect(themeButton(fixture, 'urbix').disabled).toBe(true);
    expect(themeCard(fixture, 'urbix').classList).toContain('off');
    expect(themeCard(fixture, 'urbix').textContent).toContain('غير متاح لسنترك');

    // The platform narrowed the list meanwhile: the server says so.
    themeButton(fixture, 'sneat').click();
    await fixture.whenStable();
    save(fixture).click();
    http
      .expectOne((r) => r.method === 'PUT' && r.url === '/api/branding')
      .flush(
        { errors: { defaultTheme: ['not_allowed'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();
    expect(el(fixture).querySelector('.branding-controls')!.textContent).toContain(
      'غير متاح لسنترك حاليًا',
    );
  });

  it('clears the centre’s own colours and fonts with a new theme, unless asked to keep them', async () => {
    const own: BrandingSettings = {
      ...settings,
      primaryColor: '#0f766e',
      tokens: { ...emptyTokens, fontSize: 16 },
    };
    const fixture = await render(own);
    expect(preview(fixture).style.getPropertyValue('--brand-accent')).toBe('#0f766e');

    themeButton(fixture, 'brightleaf').click();
    await fixture.whenStable();
    expect(keepLook(fixture)!.checked).toBe(false);
    // The preview shows the theme as designed, without the centre's colour and size.
    expect(preview(fixture).style.getPropertyValue('--brand-accent')).toBe('initial');
    expect(preview(fixture).style.getPropertyValue('--font-size-base')).toBe('');

    keepLook(fixture)!.click();
    await fixture.whenStable();
    expect(preview(fixture).style.getPropertyValue('--brand-accent')).toBe('#0f766e');
    keepLook(fixture)!.click();
    await fixture.whenStable();

    save(fixture).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding');
    expect(put.request.body).toEqual({
      themes: { default: 'brightleaf' },
      colors: { primaryColor: null, primaryHoverColor: null, accentColor: null },
      fonts: { font: null, fontSize: null, lineHeight: null },
    });
    put.flush({ ...settings, themes: { ...settings.themes, default: 'brightleaf' } });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();

    // The tabs it cleared follow the server: no unsaved values, the theme's own colour shows.
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
    expect(keepLook(fixture)).toBeNull();
    await openTab(fixture, 'الألوان الأساسية');
    expect(el(fixture).querySelector<HTMLInputElement>('#brand-primary')!.value).toBe(
      themes.find((t) => t.id === 'brightleaf')!.defaults.primary,
    );
  });

  it('keeps the centre’s own look with the new theme when asked', async () => {
    const fixture = await render({ ...settings, tokens: { ...emptyTokens, radius: 4 } });
    themeButton(fixture, 'sneat').click();
    await fixture.whenStable();
    keepLook(fixture)!.click();
    await fixture.whenStable();
    save(fixture).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding');
    expect(put.request.body).toEqual({ themes: { default: 'sneat' } });
    put.flush({
      ...settings,
      tokens: { ...emptyTokens, radius: 4 },
      themes: { ...settings.themes, default: 'sneat' },
    });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
  });

  it('moves between tabs with the arrow keys', async () => {
    const fixture = await render();
    tabs(fixture)[0].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
    await fixture.whenStable();
    expect(tabs(fixture)[1].getAttribute('aria-selected')).toBe('true');
    tabs(fixture)[1].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    tabs(fixture)[0].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    await fixture.whenStable();
    expect(tabs(fixture).at(-1)!.getAttribute('aria-selected')).toBe('true');
  });

  it('draws the preview in the centre’s design with the colour as it is picked', async () => {
    const fixture = await render();
    await openTab(fixture, 'الألوان الأساسية');
    expect(preview(fixture).dataset['theme']).toBe('tabler');
    expect(preview(fixture).textContent).toContain('سنتر النور');
    // With no colour of its own, the page's colour is reset so the design's shows.
    expect(preview(fixture).style.getPropertyValue('--brand-accent')).toBe('initial');
    expect(button(fixture, 'الافتراضي')!.disabled).toBe(true);

    type(el(fixture).querySelector<HTMLInputElement>('#brand-primary')!, '#FFD54F');
    await fixture.whenStable();
    expect(preview(fixture).style.getPropertyValue('--brand-accent')).toBe('#ffd54f');
    expect(el(fixture).querySelector('[role=alert]')!.textContent).toBeTruthy();

    type(el(fixture).querySelector<HTMLInputElement>('#brand-primary')!, '#7a1f5c');
    await fixture.whenStable();
    expect(preview(fixture).style.getPropertyValue('--brand-accent-text')).toBe('#ffffff');
    expect(el(fixture).querySelector('[role=alert]')).toBeNull();
  });

  it('saves only the open tab, keeping the other tabs’ unsaved values', async () => {
    const fixture = await render();
    await openTab(fixture, 'الخطوط');
    slide(el(fixture).querySelector<HTMLInputElement>('#brand-font-size')!, 16);
    await fixture.whenStable();
    expect(el(fixture).querySelector('.dirty-dot')).not.toBeNull();
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);

    await openTab(fixture, 'الألوان الأساسية');
    colourPresetsButton(fixture, 2).click();
    await fixture.whenStable();
    save(fixture).click();

    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding');
    expect(put.request.body).toEqual({
      colors: { primaryColor: colourPresets[2].color, primaryHoverColor: null, accentColor: null },
    });
    put.flush({ ...settings, primaryColor: colourPresets[2].color });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
    expect(el(fixture).querySelector('[role=status]')!.textContent).toContain('تم الحفظ');

    // The fonts tab still holds its change and its marker.
    const marked = tabs(fixture).filter((t) => t.querySelector('.dirty-dot'));
    expect(marked.map((t) => t.textContent!.replace('(غير محفوظ)', '').trim())).toEqual(['الخطوط']);
    await openTab(fixture, 'الخطوط');
    expect(el(fixture).querySelector<HTMLInputElement>('#brand-font-size')!.value).toBe('16');
  });

  function colourPresetsButton(fixture: ComponentFixture<unknown>, index: number) {
    return el(fixture).querySelectorAll<HTMLButtonElement>('button.swatch')[index];
  }

  it('resets a control to the design’s value and can drop the tab’s changes', async () => {
    const fixture = await render({ ...settings, tokens: { ...emptyTokens, radius: 4 } });
    await openTab(fixture, 'الشكل والحواف');
    const radius = el(fixture).querySelector<HTMLInputElement>('#brand-radius')!;
    expect(radius.value).toBe('4');
    el(fixture).querySelector<HTMLButtonElement>('[aria-label^="إرجاع استدارة"]')!.click();
    await fixture.whenStable();
    expect(radius.value).toBe(String(themes[0].defaults.radius));
    expect(preview(fixture).style.getPropertyValue('--radius-md')).toBe('');

    button(fixture, 'إلغاء التغييرات')!.click();
    await fixture.whenStable();
    expect(el(fixture).querySelector<HTMLInputElement>('#brand-radius')!.value).toBe('4');
    expect(save(fixture).disabled).toBe(true);
  });

  it('fills the other text colours from the design on the first change and saves all five', async () => {
    const fixture = await render();
    await openTab(fixture, 'ألوان النصوص');
    type(el(fixture).querySelector<HTMLInputElement>('#brand-cardColor')!, '#F7F7F2');
    await fixture.whenStable();
    expect(preview(fixture).style.getPropertyValue('--surface-raised')).toBe('#f7f7f2');
    save(fixture).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding');
    const d = themes[0].defaults;
    expect(put.request.body).toEqual({
      textColors: {
        textColor: d.text,
        mutedTextColor: d.muted,
        pageColor: d.page,
        cardColor: '#f7f7f2',
        borderColor: d.border,
      },
    });
    put.flush(
      { errors: { cardColor: ['too_bright'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();
    expect(
      el(fixture).querySelector('#brand-cardColor')!.closest('.token-field')!.textContent,
    ).toContain('فاتح جدًا');
    expect(save(fixture).disabled).toBe(false);
  });

  it('keeps the advanced choices closed when the feature is off', async () => {
    const fixture = await render();
    await openTab(fixture, 'التخطيط');
    expect(radio(fixture, 'layout', 1).disabled).toBe(true);
    expect(radio(fixture, 'login-style', 2).disabled).toBe(true);
    expect(el(fixture).querySelector('#brand-login-image')).toBeNull();
    expect(el(fixture).textContent).toContain('تخصيص الشكل المتقدم');
  });

  it('saves the layout tab with an empty footer as nothing and previews the login page', async () => {
    const fixture = await render({ ...settings, advancedEnabled: true, receiptFooter: 'قديم' });
    await openTab(fixture, 'التخطيط');
    pick(radio(fixture, 'layout', 1));
    await fixture.whenStable();
    expect(el(fixture).querySelector('.mock-app')!.classList).toContain('top');
    pick(radio(fixture, 'login-style', 1));
    await fixture.whenStable();
    expect(el(fixture).querySelector('.mock-login')!.getAttribute('data-style')).toBe('2');
    type(el(fixture).querySelector<HTMLInputElement>('#brand-footer')!, '   ');
    save(fixture).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding');
    expect(put.request.body).toEqual({
      general: { layout: 2, loginStyle: 2, receiptFooter: null },
    });
    put.flush({ ...settings, advancedEnabled: true, layout: 2, loginStyle: 2 });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
  });

  describe('the installed app’s icons', () => {
    const drawn = {
      180: new Blob(['a'], { type: 'image/png' }),
      192: new Blob(['b'], { type: 'image/png' }),
      512: new Blob(['c'], { type: 'image/png' }),
    };
    const undrawn: BrandingSettings = {
      ...settings,
      hasLogo: true,
      hasAppIcons: false,
      effective: { logoVersion: 4, loginImageVersion: null },
    };
    const settle = () => new Promise((resolve) => setTimeout(resolve));

    it('are drawn from the logo and sent once, without a word when it fails', async () => {
      const draw = vi.spyOn(TestBed.inject(AppIconDrawer), 'draw').mockResolvedValue(drawn);
      const fixture = await render(undrawn);
      await settle();
      expect(draw).toHaveBeenCalledExactlyOnceWith('/api/centre/logo?v=4');
      const put = http.expectOne((r) => r.method === 'PUT');
      expect(put.request.url).toBe('/api/branding/app-icons?v=4');
      const form = put.request.body as FormData;
      expect(['icon180', 'icon192', 'icon512'].map((n) => (form.get(n) as File).size)).toEqual([
        1, 1, 1,
      ]);
      put.flush(null, { status: 500, statusText: 'Error' });
      await fixture.whenStable();
      expect(el(fixture).querySelector('[role=alert]')).toBeNull();
      expect(draw).toHaveBeenCalledTimes(1);
    });

    it('are not sent by a view-only account, without a logo, or when they are there', async () => {
      const draw = vi.spyOn(TestBed.inject(AppIconDrawer), 'draw').mockResolvedValue(drawn);
      const fixture = await render({ ...undrawn, hasAppIcons: true });
      await settle();
      expect(draw).not.toHaveBeenCalled();
      fixture.destroy();
      const plain = await render({ ...settings, hasAppIcons: false });
      await settle();
      expect(draw).not.toHaveBeenCalled();
      plain.destroy();

      const viewer = TestBed.createComponent(BrandingEditorComponent);
      viewer.componentRef.setInput('centreId', 7);
      viewer.componentRef.setInput('readOnly', true);
      viewer.detectChanges();
      http.expectOne('/api/platform/centres/7/branding').flush(undrawn);
      await viewer.whenStable();
      await settle();
      expect(draw).not.toHaveBeenCalled();
    });
  });

  it('holds a new logo until it is saved, showing it on light and dark', async () => {
    const created = vi.fn(() => 'blob:logo');
    const revoked = vi.fn();
    vi.stubGlobal(
      'URL',
      Object.assign(URL, { createObjectURL: created, revokeObjectURL: revoked }),
    );
    const fixture = await render({
      ...settings,
      hasLogo: true,
      effective: { logoVersion: 2, loginImageVersion: null },
    });
    await openTab(fixture, 'الشعار');
    const sources = () =>
      Array.from(el(fixture).querySelectorAll<HTMLImageElement>('.logo-surface img')).map((i) =>
        i.getAttribute('src'),
      );
    expect(sources()).toEqual(['/api/centre/logo?v=2', '/api/centre/logo?v=2']);
    const box = el(fixture).querySelector<HTMLInputElement>('#brand-logo')!;

    chooseFile(box, new File([new Uint8Array(200 * 1024 + 1)], 'big.png', { type: 'image/png' }));
    await fixture.whenStable();
    expect(el(fixture).querySelector('fieldset [role=alert]')!.textContent).toContain('حجم');
    chooseFile(box, new File([new Uint8Array(10)], 'logo.gif', { type: 'image/gif' }));
    await fixture.whenStable();
    expect(el(fixture).querySelector('fieldset [role=alert]')!.textContent).toContain('PNG');

    const file = new File([new Uint8Array(10)], 'logo.png', { type: 'image/png' });
    chooseFile(box, file);
    await fixture.whenStable();
    // Nothing is sent yet; the old logo stays until the save.
    expect(sources()).toEqual(['blob:logo', 'blob:logo']);
    expect(el(fixture).querySelector('.mock-bar img.logo')!.getAttribute('src')).toBe('blob:logo');

    save(fixture).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/branding/logo');
    expect((put.request.body as FormData).get('file')).toBe(file);
    put.flush({
      ...settings,
      hasLogo: true,
      effective: { logoVersion: 3, loginImageVersion: null },
    });
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
    expect(sources()).toEqual(['/api/centre/logo?v=3', '/api/centre/logo?v=3']);
    expect(revoked).toHaveBeenCalledWith('blob:logo');

    button(fixture, 'حذف الشعار')!.click();
    await fixture.whenStable();
    expect(sources()).toEqual([]);
    save(fixture).click();
    http.expectOne((r) => r.method === 'DELETE' && r.url === '/api/branding/logo').flush(settings);
    http.expectOne('/api/centre').flush(centre);
    await fixture.whenStable();
    vi.unstubAllGlobals();
  });

  it('lets the platform pick a centre’s theme, the themes it may use and the switcher', async () => {
    const fixture = await render(
      { ...settings, themes: { allowed: ['tabler'], default: 'tabler' } },
      5,
    );
    expect(preview(fixture).textContent).toContain('سنتر المستقبل');
    const cards = () => Array.from(el(fixture).querySelectorAll<HTMLElement>('.ready-theme'));
    expect(cards().map((c) => c.dataset['design'])).toEqual(themes.map((t) => t.id));
    const box = (id: string) =>
      themeCard(fixture, id).querySelector<HTMLInputElement>('input[type=checkbox]')!;
    // The picked theme stays available; the platform may pick any other.
    expect(box('tabler').checked).toBe(true);
    expect(box('tabler').disabled).toBe(true);
    expect(themeButton(fixture, 'urbix').disabled).toBe(false);
    expect(themeCard(fixture, 'urbix').classList).toContain('off');

    pick(box('brightleaf'));
    await fixture.whenStable();
    // Picking a theme makes it available too.
    themeButton(fixture, 'shams').click();
    pick(el(fixture).querySelector<HTMLInputElement>('input[role=switch]')!);
    await fixture.whenStable();
    expect(box('shams').checked).toBe(true);
    expect(box('shams').disabled).toBe(true);
    expect(box('tabler').disabled).toBe(false);
    expect(preview(fixture).dataset['theme']).toBe('shams');
    expect(el(fixture).querySelector('.switch-row')!.textContent).toContain('3 ثيمات');

    save(fixture).click();
    const put = http.expectOne(
      (r) => r.method === 'PUT' && r.url === '/api/platform/centres/5/branding',
    );
    expect(put.request.body).toEqual({
      themes: { allowed: ['tabler', 'brightleaf', 'shams'], default: 'shams' },
    });
    const chosen = { allowed: ['tabler', 'brightleaf', 'shams'], default: 'shams' };
    put.flush({ ...settings, themes: chosen });
    const feature = http.expectOne(
      (r) => r.method === 'PUT' && r.url === '/api/platform/centres/5/features/theme_switcher',
    );
    expect(feature.request.body).toEqual({ enabled: true });
    feature.flush({});
    http
      .expectOne('/api/platform/centres/5/branding')
      .flush({ ...settings, themes: chosen, themeSwitcherEnabled: true });
    await fixture.whenStable();
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
    expect(el(fixture).querySelector('[role=status]')!.textContent).toContain('تم الحفظ');
  });

  it('lets the platform take a theme off a centre’s list, never the picked one', async () => {
    const fixture = await render(
      { ...settings, themes: { allowed: ['tabler', 'urbix'], default: 'tabler' } },
      5,
    );
    const box = (id: string) =>
      themeCard(fixture, id).querySelector<HTMLInputElement>('input[type=checkbox]')!;
    expect(box('tabler').disabled).toBe(true);
    box('urbix').checked = false;
    box('urbix').dispatchEvent(new Event('change'));
    await fixture.whenStable();
    expect(box('urbix').checked).toBe(false);
    expect(themeCard(fixture, 'urbix').classList).toContain('off');
    expect(themeButton(fixture, 'tabler').getAttribute('aria-pressed')).toBe('true');
  });

  it('offers ready colours that all pass the contrast rule, with the design’s first', () => {
    expect(colourPresets[0].color).toBeNull();
    for (const preset of colourPresets.slice(1)) {
      expect(isReadable(preset.color!)).toBe(true);
    }
  });

  describe('on the platform’s own settings', () => {
    async function renderPlatform(): Promise<ComponentFixture<BrandingEditorComponent>> {
      const fixture = TestBed.createComponent(BrandingEditorComponent);
      fixture.componentRef.setInput('platform', true);
      fixture.componentRef.setInput('name', 'إدارة المنصة');
      fixture.detectChanges();
      http
        .expectOne('/api/platform/branding')
        .flush({ ...settings, advancedEnabled: true, themeSwitcherEnabled: true });
      await fixture.whenStable();
      return fixture;
    }

    it('has the platform’s tabs, without the centre-only ones', async () => {
      const fixture = await renderPlatform();
      expect(tabs(fixture).map((t) => t.textContent!.trim())).toEqual([
        'الثيمات الجاهزة',
        'الألوان الأساسية',
        'ألوان النصوص والخلفيات',
        'الشعار',
        'الخطوط',
        'الحواف والكثافة',
      ]);
    });

    it('saves to the platform, never to a centre', async () => {
      const fixture = await renderPlatform();
      await openTab(fixture, 'الألوان الأساسية');
      el(fixture).querySelectorAll<HTMLButtonElement>('button.swatch')[1].click();
      fixture.detectChanges();
      save(fixture).click();
      const put = http.expectOne('/api/platform/branding');
      expect(put.request.method).toBe('PUT');
      expect(Object.keys(put.request.body as object)).toEqual(['colors']);
      put.flush(settings);
      await fixture.whenStable();
      http.expectOne('/api/platform/branding/view').flush({});
    });

    it('picks only its own theme, keeping every theme available', async () => {
      const fixture = await renderPlatform();
      expect(el(fixture).textContent).not.toContain('متاح للسنتر');
      expect(el(fixture).querySelector('input[role=switch]')).toBeNull();
      expect(el(fixture).textContent).toContain('لا يغيّر شكل أي سنتر');
      const sneat = themeButton(fixture, 'sneat');
      expect(sneat.disabled).toBe(false);
      sneat.click();
      fixture.detectChanges();
      save(fixture).click();
      const put = http.expectOne('/api/platform/branding');
      expect(put.request.body).toEqual({
        themes: { allowed: themes.map((t) => t.id), default: 'sneat' },
      });
      put.flush({ ...settings, themes: { allowed: themes.map((t) => t.id), default: 'sneat' } });
      await fixture.whenStable();
      http.expectOne('/api/platform/branding/view').flush({});
    });
  });

  describe('on a plan without the centre’s own look', () => {
    // What an earlier, bigger plan left behind: kept on the server, not shown.
    const kept: BrandingSettings = {
      ...settings,
      lookEnabled: false,
      primaryColor: '#7a1f5c',
      density: 2,
      tokens: { ...emptyTokens, font: 2, radius: 12 },
      themes: { ...settings.themes, default: 'shams' },
    };

    it('offers the logo and the footer only, and says where the rest is', async () => {
      const fixture = await render(kept);
      expect(tabs(fixture).map((t) => t.textContent!.trim())).toEqual([
        'الشعار',
        'التخطيط والدخول',
      ]);
      expect(tabs(fixture)[0].getAttribute('aria-selected')).toBe('true');
      expect(el(fixture).querySelector('.look-note')!.textContent).toContain('الخطة المتوسطة');
    });

    it('previews the design as it is and saves the footer alone', async () => {
      const fixture = await render(kept);
      const preview = el(fixture).querySelector('app-branding-preview')!;
      expect(preview.innerHTML).not.toContain('#7a1f5c');
      expect(el(fixture).textContent).toContain(`معاينة بتصميم «${themes[0].nameAr}»`);

      await openTab(fixture, 'التخطيط والدخول');
      type(el(fixture).querySelector<HTMLInputElement>('#brand-footer')!, 'شكرًا');
      await fixture.whenStable();
      save(fixture).click();
      const put = http.expectOne('/api/branding');
      expect(put.request.body).toEqual({
        general: { layout: 1, loginStyle: 1, receiptFooter: 'شكرًا' },
      });
      put.flush({ ...kept, receiptFooter: 'شكرًا' });
      await fixture.whenStable();
      http.match('/api/centre').forEach((r) => r.flush(centre));
      expect(el(fixture).querySelector('.status.success')).not.toBeNull();
    });
  });
});
