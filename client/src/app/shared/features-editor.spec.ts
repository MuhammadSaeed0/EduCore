import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CentreFeatures } from '../core/api/models';
import { CentreService } from '../core/centre.service';
import { useCentre } from '../testing/centre';
import { FeaturesEditorComponent } from './features-editor';

describe('FeaturesEditorComponent', () => {
  let http: HttpTestingController;

  const basic: CentreFeatures = {
    planCode: 'basic',
    planName: 'الأساسية',
    features: [
      {
        key: 'attendance',
        tier: 1,
        isAvailable: true,
        inPlan: true,
        isEnabled: true,
        platformOnly: false,
      },
      {
        key: 'billing',
        tier: 1,
        isAvailable: true,
        inPlan: true,
        isEnabled: false,
        platformOnly: false,
      },
      {
        key: 'exams',
        tier: 2,
        isAvailable: false,
        inPlan: false,
        isEnabled: false,
        platformOnly: false,
      },
      {
        key: 'expenses',
        tier: 2,
        isAvailable: true,
        inPlan: false,
        isEnabled: false,
        platformOnly: false,
      },
    ],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    useCentre(['attendance']);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(): Promise<ComponentFixture<FeaturesEditorComponent>> {
    const fixture = TestBed.createComponent(FeaturesEditorComponent);
    fixture.detectChanges();
    http.expectOne('/api/features').flush(basic);
    await fixture.whenStable();
    return fixture;
  }

  const el = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;
  const row = (fixture: ComponentFixture<unknown>, key: string) =>
    el(fixture).querySelector(`tr[data-key="${key}"]`)!;

  it('names each switch after its feature, not its state', async () => {
    const fixture = await render();
    const boxes = Array.from(
      el(fixture).querySelectorAll<HTMLInputElement>('input[type=checkbox]'),
    );
    const names = boxes.map((box) =>
      box
        .getAttribute('aria-labelledby')!
        .split(' ')
        .map((id) => el(fixture).querySelector(`[id="${id}"]`)!.textContent!.trim())
        .join(' '),
    );
    expect(names).toEqual(['الحضور والغياب', 'الاشتراكات والمدفوعات']);
    // The state is still shown beside the switch, as its own text.
    expect(boxes[0].closest('label')!.textContent!.trim()).toBe('مفعلة');
    expect(boxes[1].closest('label')!.textContent!.trim()).toBe('غير مفعلة');
  });

  it('shows the plan, toggles for its features and why the others cannot be switched', async () => {
    const fixture = await render();
    expect(el(fixture).textContent).toContain('الأساسية');
    expect(row(fixture, 'attendance').textContent).toContain('الحضور والغياب');
    expect(row(fixture, 'attendance').querySelector<HTMLInputElement>('input')!.checked).toBe(true);
    expect(row(fixture, 'billing').querySelector<HTMLInputElement>('input')!.checked).toBe(false);
    expect(row(fixture, 'exams').querySelector('input')).toBeNull();
    expect(row(fixture, 'exams').textContent).toContain('قريبًا');
    expect(row(fixture, 'expenses').querySelector('input')).toBeNull();
    expect(row(fixture, 'expenses').textContent).toContain('غير متاحة في خطة السنتر');
  });

  it('switches a feature on, then reloads the list and the centre', async () => {
    const fixture = await render();
    const box = row(fixture, 'billing').querySelector<HTMLInputElement>('input')!;
    box.checked = true;
    box.dispatchEvent(new Event('change'));

    await fixture.whenStable();
    // A second press while saving keeps focus but is put back, with no second request.
    expect(box.disabled).toBe(false);
    expect(box.getAttribute('aria-disabled')).toBe('true');
    const other = row(fixture, 'attendance').querySelector<HTMLInputElement>('input')!;
    other.checked = false;
    other.dispatchEvent(new Event('change'));
    expect(other.checked).toBe(true);

    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/features/billing');
    expect(put.request.body).toEqual({ enabled: true });
    put.flush({ ...basic.features[1], isEnabled: true, platformOnly: false });
    http.expectOne('/api/features').flush({
      ...basic,
      features: basic.features.map((f) =>
        f.key === 'billing' ? { ...f, isEnabled: true, platformOnly: false } : f,
      ),
    });
    http.expectOne('/api/centre').flush({
      slug: 'alnoor',
      name: 'سنتر النور',
      currency: 'EGP',
      primaryHostName: null,
      features: ['attendance', 'billing'],
    });
    await fixture.whenStable();

    expect(TestBed.inject(CentreService).hasFeature('billing')).toBe(true);
    expect(row(fixture, 'billing').querySelector<HTMLInputElement>('input')!.checked).toBe(true);
  });

  it('shows why a switch was refused and shows the saved state again', async () => {
    const fixture = await render();
    const box = row(fixture, 'billing').querySelector<HTMLInputElement>('input')!;
    box.checked = true;
    box.dispatchEvent(new Event('change'));

    http
      .expectOne('/api/features/billing')
      .flush(
        { status: 409, errors: { key: ['not_in_plan'] } },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne('/api/features').flush(basic);
    await fixture.whenStable();

    expect(el(fixture).querySelector('[role="alert"]')!.textContent).toContain(
      'هذه الميزة غير متاحة في خطة السنتر.',
    );
    expect(row(fixture, 'billing').querySelector<HTMLInputElement>('input')!.checked).toBe(false);
    expect(TestBed.inject(CentreService).hasFeature('billing')).toBe(false);
  });

  it('switches a feature of any centre on the platform site, without touching the signed-in centre', async () => {
    const fixture = TestBed.createComponent(FeaturesEditorComponent);
    fixture.componentRef.setInput('centreId', 5);
    fixture.componentRef.setInput('planCode', 'basic');
    fixture.detectChanges();
    http.expectOne('/api/platform/centres/5/features').flush(basic);
    await fixture.whenStable();

    const box = row(fixture, 'billing').querySelector<HTMLInputElement>('input')!;
    box.checked = true;
    box.dispatchEvent(new Event('change'));
    const put = http.expectOne(
      (r) => r.method === 'PUT' && r.url === '/api/platform/centres/5/features/billing',
    );
    expect(put.request.body).toEqual({ enabled: true });
    put.flush({ ...basic.features[1], isEnabled: true, platformOnly: false });
    http.expectOne('/api/platform/centres/5/features').flush(basic);
    // No reload of the signed-in site's own centre.
    http.expectNone('/api/centre');

    // A new plan reloads the list.
    fixture.componentRef.setInput('planCode', 'full');
    fixture.detectChanges();
    http
      .expectOne('/api/platform/centres/5/features')
      .flush({ ...basic, planCode: 'full', planName: 'الكاملة' });
    await fixture.whenStable();
    expect(el(fixture).textContent).toContain('الكاملة');
  });
});
