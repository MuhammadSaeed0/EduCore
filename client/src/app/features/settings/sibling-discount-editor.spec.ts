import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SiblingDiscountRule } from '../../core/api/models';
import { useCentre } from '../../testing/centre';
import { SiblingDiscountEditorComponent } from './sibling-discount-editor';

const none: SiblingDiscountRule = {
  kind: null,
  percentBasisPoints: null,
  amountPiasters: null,
  allSiblings: false,
};

describe('SiblingDiscountEditorComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(start: SiblingDiscountRule = none) {
    const fixture = TestBed.createComponent(SiblingDiscountEditorComponent);
    fixture.detectChanges();
    http.expectOne('/api/charges/sibling-discount').flush(start);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const pick = async (name: string, value: string) => {
      const radio = el.querySelector<HTMLInputElement>(`input[name="${name}"][value="${value}"]`)!;
      radio.checked = true;
      radio.dispatchEvent(new Event('change'));
      await fixture.whenStable();
    };
    const type = async (value: string) => {
      const box = el.querySelector<HTMLInputElement>('#sibling-value')!;
      box.value = value;
      box.dispatchEvent(new Event('input'));
      await fixture.whenStable();
    };
    const save = () => el.querySelector<HTMLButtonElement>('button[type=submit]')!;
    return { fixture, el, pick, type, save };
  }

  it('starts with no discount and nothing to save', async () => {
    const { fixture, el, save } = await render();
    expect(el.querySelector<HTMLInputElement>('input[value="none"]')!.checked).toBe(true);
    expect(el.querySelector('#sibling-value')).toBeNull();
    expect(save().disabled).toBe(true);
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
    // What the rule does not touch is said before it is turned on.
    expect(el.textContent).toContain('الاشتراكات الموجودة لا تتغير');
  });

  it('saves a percentage for every sibling', async () => {
    const { fixture, el, pick, type, save } = await render();
    await pick('sibling-kind', 'Percentage');
    await type('12.5');
    await pick('sibling-who', 'all');
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);
    save().click();
    const request = http.expectOne('/api/charges/sibling-discount');
    expect(request.request.method).toBe('PUT');
    const rule = {
      kind: 'Percentage',
      percentBasisPoints: 1250,
      amountPiasters: null,
      allSiblings: true,
    };
    expect(request.request.body).toEqual(rule);
    request.flush(rule);
    await fixture.whenStable();
    expect(el.querySelector('[role=status]')!.textContent).toContain('تم حفظ خصم الإخوة');
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
  });

  it('shows the saved amount and turns the discount off', async () => {
    const { el, pick, save } = await render({
      kind: 'Fixed',
      percentBasisPoints: null,
      amountPiasters: 5000,
      allSiblings: false,
    });
    expect(el.querySelector<HTMLInputElement>('#sibling-value')!.value).toBe('50');
    expect(el.querySelector<HTMLInputElement>('input[value="second"]')!.checked).toBe(true);
    await pick('sibling-kind', 'none');
    save().click();
    const request = http.expectOne('/api/charges/sibling-discount');
    expect(request.request.body).toEqual(none);
    request.flush(none);
  });

  it('refuses a value that is not a number, and shows the server refusing one out of range', async () => {
    const { fixture, el, pick, type, save } = await render();
    await pick('sibling-kind', 'Percentage');
    await type('كتير');
    save().click();
    await fixture.whenStable();
    http.expectNone('/api/charges/sibling-discount');
    expect(el.querySelector('app-field-errors')!.textContent!.trim()).not.toBe('');

    await type('150');
    save().click();
    http
      .expectOne('/api/charges/sibling-discount')
      .flush(
        { errors: { percentBasisPoints: ['out_of_range'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();
    expect(el.querySelector('app-field-errors')!.textContent!.trim()).not.toBe('');
  });
});
