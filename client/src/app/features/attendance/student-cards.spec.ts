import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { StudentCard } from '../../core/api/models';
import { ConfirmService } from '../../shared/confirm';
import { signInAs } from '../../testing/test-helpers';
import { StudentCardsPage, groupedCode } from './student-cards.page';

const sara: StudentCard = {
  studentId: 7,
  fullName: 'سارة محمود',
  gradeName: 'الصف الأول الثانوي',
  cardCode: '402718395561',
};
const omar: StudentCard = {
  studentId: 8,
  fullName: 'عمر خالد',
  gradeName: null,
  cardCode: '918273645501',
};

describe('attendance cards', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'students/:id/card', component: StudentCardsPage, data: { cards: 'student' } },
          { path: 'groups/:id/cards', component: StudentCardsPage, data: { cards: 'group' } },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  async function open(url: string, api: string, body: StudentCard | StudentCard[]) {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create(url);
    http.expectOne(api).flush(body);
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  const button = (el: HTMLElement, text: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text);

  it('groups the code in fours to read it out', () => {
    expect(groupedCode('402718395561')).toBe('4027 1839 5561');
  });

  it('shows a student’s card with the QR, name, grade and code', async () => {
    const { el } = await open('/students/7/card', '/api/students/7/card', sara);
    const card = el.querySelector('.student-card')!;
    expect(card.querySelector('.student-card-name')!.textContent).toBe('سارة محمود');
    expect(card.querySelector('.student-card-grade')!.textContent).toBe('الصف الأول الثانوي');
    expect(card.querySelector('.student-card-code')!.textContent).toBe('4027 1839 5561');
    expect(card.querySelector('svg')!.getAttribute('aria-label')).toBe('كود حضور سارة محمود');
    expect(el.querySelector('a[href="/students/7"]')).not.toBeNull();
    expect(button(el, 'طباعة')).toBeDefined();
  });

  it('gives a new card for a lost one after asking', async () => {
    const { harness, el } = await open('/students/7/card', '/api/students/7/card', sara);
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    button(el, 'كارت جديد بدل المفقود')!.click();
    await harness.fixture.whenStable();
    expect(ask).toHaveBeenCalledWith(
      expect.stringContaining('الكارت القديم عن العمل'),
      'كارت جديد',
    );
    http.expectNone('/api/students/7/card/renew');

    ask.mockResolvedValue(true);
    button(el, 'كارت جديد بدل المفقود')!.click();
    await harness.fixture.whenStable();
    const request = http.expectOne('/api/students/7/card/renew');
    expect(request.request.method).toBe('POST');
    request.flush({ ...sara, cardCode: '555566667777' });
    await harness.fixture.whenStable();
    expect(el.querySelector('.student-card-code')!.textContent).toBe('5555 6666 7777');
    expect(el.querySelector('.status.success')!.textContent).toContain('صدر كارت جديد');
  });

  it('prints every card of a group together', async () => {
    const { el } = await open('/groups/5/cards', '/api/groups/5/cards', [sara, omar]);
    expect(el.querySelector('h1')!.textContent).toBe('كروت الحضور');
    expect(el.querySelectorAll('.student-card').length).toBe(2);
    expect(el.querySelectorAll('.student-card-grade').length).toBe(1);
    expect(el.textContent).toContain('2 كارت');
    expect(button(el, 'كارت جديد بدل المفقود')).toBeUndefined();
    expect(el.querySelector('a[href="/groups/5"]')).not.toBeNull();
  });

  it('says when the group has no students', async () => {
    const { el } = await open('/groups/5/cards', '/api/groups/5/cards', []);
    expect(el.querySelector('.status')!.textContent).toContain('لا يوجد طلاب');
    expect(button(el, 'طباعة')).toBeUndefined();
  });
});
