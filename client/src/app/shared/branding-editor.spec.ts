import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { BrandingSettings } from '../core/api/branding.api';
import { emptyTokens, isReadable } from '../core/branding';
import { themes } from '../core/theme.service';
import { useCentre } from '../testing/centre';
import { type } from '../testing/test-helpers';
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
  tokens: emptyTokens,
  themes: { allowed: ['tabler'], default: 'tabler' },
  themeSwitcherEnabled: false,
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

  it('shows the six tabs to a manager in one row, and the designs tab only on the platform', async () => {
    const own = await render();
    expect(tabs(own).map((t) => t.textContent!.trim())).toEqual([
      'الألوان الأساسية',
      'ألوان النصوص والخلفيات',
      'الشعار',
      'الخطوط',
      'الشكل والحواف',
      'التخطيط والدخول',
    ]);
    expect(tabs(own)[0].getAttribute('aria-selected')).toBe('true');
    expect(el(own).querySelector('[role=tablist]')!.classList).toContain('branding-tabs');

    const platform = await render(settings, 5);
    expect(tabs(platform).at(-1)!.textContent!.trim()).toBe('التصميمات المتاحة');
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

  it('lets the platform pick the designs, the default and the switcher', async () => {
    const fixture = await render(settings, 5);
    expect(preview(fixture).textContent).toContain('سنتر المستقبل');
    await openTab(fixture, 'التصميمات');
    const cards = () => Array.from(el(fixture).querySelectorAll<HTMLElement>('.design-card'));
    expect(cards().map((c) => c.dataset['design'])).toEqual(themes.map((t) => t.id));
    expect(cards()[0].textContent).toContain('الافتراضي');
    // The only allowed design cannot be turned off.
    expect(cards()[0].querySelector<HTMLInputElement>('input[type=checkbox]')!.disabled).toBe(true);

    for (const index of [1, 4]) {
      pick(cards()[index].querySelector<HTMLInputElement>('input[type=checkbox]')!);
    }
    pick(radio(fixture, 'default-design', 4));
    pick(el(fixture).querySelector<HTMLInputElement>('input[role=switch]')!);
    await fixture.whenStable();
    expect(preview(fixture).dataset['theme']).toBe('shams');
    expect(el(fixture).querySelector('.switch-row')!.textContent).toContain('3 تصميمات');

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

  it('moves the default when its design is turned off', async () => {
    const fixture = await render(
      { ...settings, themes: { allowed: ['tabler', 'urbix'], default: 'tabler' } },
      5,
    );
    await openTab(fixture, 'التصميمات');
    const box = el(fixture).querySelector<HTMLInputElement>(
      '[data-design="tabler"] input[type=checkbox]',
    )!;
    box.checked = false;
    box.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    expect(radio(fixture, 'default-design', 2).checked).toBe(true);
    expect(radio(fixture, 'default-design', 0).disabled).toBe(true);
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
        'الألوان الأساسية',
        'ألوان النصوص والخلفيات',
        'الشعار',
        'الخطوط',
        'الحواف والكثافة',
        'التصميم الافتراضي',
      ]);
    });

    it('saves to the platform, never to a centre', async () => {
      const fixture = await renderPlatform();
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

    it('picks only the default design, keeping every design available', async () => {
      const fixture = await renderPlatform();
      await openTab(fixture, 'التصميم الافتراضي');
      expect(el(fixture).textContent).not.toContain('متاح للسنتر');
      expect(el(fixture).textContent).not.toContain('السماح بالتبديل');
      const sneat = el(fixture).querySelector<HTMLInputElement>(
        '[data-design="sneat"] input[type=radio]',
      )!;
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
});
