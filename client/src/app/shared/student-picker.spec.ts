import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { StudentListItem } from '../core/api/models';
import { type } from '../testing/test-helpers';
import { StudentPickerComponent } from './student-picker';

describe('StudentPickerComponent', () => {
  let http: HttpTestingController;
  const found = (id: number, fullName: string): StudentListItem => ({
    id,
    fullName,
    phone: '0101111111' + id,
    gradeId: 1,
    gradeName: 'الصف الأول',
    guardianName: null,
    guardianPhone: null,
    isActive: true,
    activeGroups: 0,
  });

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
  });

  it('searches active students, marks excluded ones and reports the pick', () => {
    const fixture = TestBed.createComponent(StudentPickerComponent);
    fixture.componentRef.setInput('excludeIds', [2]);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const picked: StudentListItem[] = [];
    fixture.componentInstance.picked.subscribe((s) => picked.push(s));

    type(el.querySelector('input')!, 'سارة');
    vi.advanceTimersByTime(300);
    const search = http.expectOne((r) => r.url === '/api/students');
    expect(search.request.params.toString()).toBe('search=%D8%B3%D8%A7%D8%B1%D8%A9&pageSize=10');
    search.flush({
      items: [found(1, 'سارة أحمد'), found(2, 'سارة علي')],
      total: 2,
      page: 1,
      pageSize: 10,
    });
    fixture.detectChanges();

    const options = Array.from(el.querySelectorAll<HTMLButtonElement>('.picker-option'));
    expect(options.map((o) => o.disabled)).toEqual([false, true]);
    expect(options[1].textContent).toContain('مسجل بالفعل');

    options[0].click();
    fixture.detectChanges();
    expect(picked.map((s) => s.id)).toEqual([1]);
    expect(el.querySelector('input')!.value).toBe('');
    expect(el.querySelector('.picker-results')).toBeNull();
  });
});
