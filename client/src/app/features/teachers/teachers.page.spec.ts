import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { signInAs, type } from '../../testing/test-helpers';
import { TeachersPage } from './teachers.page';

describe('TeachersPage', () => {
  let http: HttpTestingController;
  const teachers = [
    { id: 1, fullName: 'أحمد علي', phone: '01011111111', notes: null, isActive: true },
    { id: 2, fullName: 'منى حسن', phone: '01222222222', notes: 'رياضيات', isActive: true },
  ];

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(role: 'Manager' | 'Employee'): Promise<HTMLElement> {
    await signInAs(role);
    const fixture = TestBed.createComponent(TeachersPage);
    fixture.detectChanges();
    http.expectOne('/api/teachers').flush(teachers);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  const buttons = (el: HTMLElement) =>
    Array.from(el.querySelectorAll('button')).map((b) => b.textContent!.trim());

  it('lets employees view teachers but not change them', async () => {
    const el = await render('Employee');
    expect(el.querySelectorAll('tbody tr')).toHaveLength(2);
    expect(buttons(el)).not.toContain('مدرس جديد');
    expect(buttons(el)).not.toContain('تعديل');
  });

  it('lets managers add teachers', async () => {
    const el = await render('Manager');
    expect(buttons(el)).toContain('مدرس جديد');
  });

  it('searches by name and by phone, including Arabic digits', async () => {
    const el = await render('Employee');
    const search = el.querySelector<HTMLInputElement>('input[type=search]')!;
    const names = () =>
      Array.from(el.querySelectorAll('tbody tr td:first-child')).map((td) => td.textContent);

    type(search, 'منى');
    TestBed.tick();
    expect(names()).toEqual(['منى حسن']);

    type(search, '٠١٠١');
    TestBed.tick();
    expect(names()).toEqual(['أحمد علي']);
  });

  it('finds a teacher by any part of the phone, however it is typed', async () => {
    const el = await render('Employee');
    const search = el.querySelector<HTMLInputElement>('input[type=search]')!;
    const names = () =>
      Array.from(el.querySelectorAll('tbody tr td:first-child')).map((td) => td.textContent);

    for (const term of ['222', '0122 2222', '0122-222', '+20 122', '00201222222222']) {
      type(search, term);
      TestBed.tick();
      expect(names(), term).toEqual(['منى حسن']);
    }

    type(search, '333');
    TestBed.tick();
    expect(names()).toEqual(['لا يوجد مدرسون.']);
  });
});
