import {
  Component,
  ElementRef,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, forkJoin, of } from 'rxjs';
import { AttendanceApi } from '../../core/api/attendance.api';
import { GroupsApi } from '../../core/api/groups.api';
import { Group, ScanOutcome, ScanResult, SessionChange } from '../../core/api/models';
import { SessionChangesApi } from '../../core/api/session-changes.api';
import { Clock } from '../../shared/clock';
import { failureText, readApiFailure } from '../../shared/errors';
import { IconComponent } from '../../shared/icon';
import { sessionsOn } from '../../shared/session-changes';

/** The same card read again within this time is a double read, not a second scan. */
export const repeatWindowMs = 4000;

/** Scans kept in the list under the result. */
const recentKept = 8;

/** What a scanner or a person typed, with Arabic digits read as digits and spaces dropped. */
export function cardDigits(text: string): string {
  return text
    .replace(/[٠-٩]/g, (d) => String(d.charCodeAt(0) - 0x0660))
    .replace(/[۰-۹]/g, (d) => String(d.charCodeAt(0) - 0x06f0))
    .replace(/\s/g, '');
}

/** "16:30:00" → minutes since midnight. */
function minutes(time: string): number {
  const [h, m] = time.split(':').map(Number);
  return h * 60 + m;
}

/** "16:30:00" → "4:30 م". */
export function clockTime(time: string): string {
  const total = minutes(time);
  const h = Math.floor(total / 60);
  const m = total % 60;
  const hour12 = h % 12 === 0 ? 12 : h % 12;
  return `${hour12}:${String(m).padStart(2, '0')} ${h < 12 ? 'ص' : 'م'}`;
}

interface TodayGroup {
  group: Group;
  /** The group's start time today, when it meets today. */
  startsAt: string | null;
  endsAt: string | null;
}

/**
 * Today's groups first, in the order they start; the rest by name. The preselected group is the
 * one meeting now (from half an hour before it starts until it ends), else the next one today.
 */
export function orderForToday(
  groups: Group[],
  today: string,
  nowMinutes: number,
  changes: readonly SessionChange[] = [],
): { ordered: TodayGroup[]; current: Group | null } {
  const rows = groups.map((group): TodayGroup => {
    const slot = sessionsOn(group, today, changes).find((s) => !s.cancelled);
    return { group, startsAt: slot?.startTime ?? null, endsAt: slot?.endTime ?? null };
  });
  const meeting = rows
    .filter((r) => r.startsAt !== null)
    .sort((a, b) => minutes(a.startsAt!) - minutes(b.startsAt!));
  const others = rows
    .filter((r) => r.startsAt === null)
    .sort((a, b) => a.group.name.localeCompare(b.group.name, 'ar'));
  const now = meeting.find(
    (r) => nowMinutes >= minutes(r.startsAt!) - 30 && nowMinutes <= minutes(r.endsAt!),
  );
  const next = meeting.find((r) => minutes(r.startsAt!) > nowMinutes);
  return { ordered: [...meeting, ...others], current: (now ?? next)?.group ?? null };
}

interface Shown {
  tone: 'success' | 'info' | 'error';
  text: string;
  at: string;
}

/**
 * Attendance at the door: staff pick the group and scan each student's card, with a USB or
 * hand scanner (it types the code and Enter into the box) or the device's camera. Each scan
 * marks the student present in the group's session today; students outside the group are refused.
 */
@Component({
  selector: 'app-scan-page',
  imports: [IconComponent, RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>الحضور بالكارت</h1>
        <p class="muted">
          اختر المجموعة، ثم امسح كارت كل طالب. يُسجَّل الطالب حاضرًا في حصة اليوم، ويبقى تعديل الحضور
          يدويًا من كشف الحضور.
        </p>
      </div>
    </div>

    @if (loadError(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <section class="card scan-panel" aria-label="مسح الكروت">
      <div class="scan-fields">
        <div>
          <label for="scan-group">المجموعة</label>
          <select id="scan-group" (change)="chooseGroup($any($event.target).value)">
            <option value="" disabled [selected]="groupId() === null">اختر المجموعة</option>
            @for (row of groups(); track row.group.id) {
              <option [value]="row.group.id" [selected]="row.group.id === groupId()">
                {{ row.group.name }}{{ row.startsAt ? ' · اليوم ' + time(row.startsAt) : '' }}
              </option>
            }
          </select>
        </div>
        <div>
          <label for="card-code">كود الكارت</label>
          <input
            #codeInput
            id="card-code"
            inputmode="numeric"
            autocomplete="off"
            spellcheck="false"
            dir="ltr"
            placeholder="امسح الكارت أو اكتب الكود"
            [disabled]="!groupId()"
            (keydown)="onKey($event)"
            (blur)="keepFocus($event)"
          />
        </div>
      </div>

      @if (groupId(); as id) {
        <div class="actions">
          @if (camera()) {
            <button type="button" class="secondary" (click)="stopCamera()">إيقاف الكاميرا</button>
          } @else {
            <button type="button" class="secondary" (click)="startCamera()">
              <app-icon name="scan" /> المسح بالكاميرا
            </button>
          }
          <a class="button secondary" [routerLink]="['/groups', id, 'attendance', today]"
            >كشف الحضور اليدوي</a
          >
        </div>
      }

      <video
        #video
        class="scan-camera"
        [hidden]="!camera()"
        playsinline
        muted
        aria-label="صورة الكاميرا"
      ></video>
      @if (cameraError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      <div [class]="'scan-result ' + (shown()?.tone ?? '')" aria-live="assertive">
        @if (shown(); as s) {
          <p>{{ s.text }}</p>
        } @else if (groupId()) {
          <p class="muted">جاهز للمسح.</p>
        } @else {
          <p class="muted">اختر المجموعة أولًا.</p>
        }
      </div>
      @if (groupId() && presentCount() !== null) {
        <p class="scan-count">الحاضرون اليوم: {{ presentCount() }}</p>
      }
    </section>

    @if (recent().length) {
      <section class="card" aria-labelledby="recent-title">
        <h2 id="recent-title">آخر عمليات المسح</h2>
        <ul class="scan-recent">
          @for (item of recent(); track $index) {
            <li [class]="item.tone">
              <span>{{ item.text }}</span>
              <span class="muted" dir="ltr">{{ item.at }}</span>
            </li>
          }
        </ul>
      </section>
    }
  `,
})
export class ScanPage implements OnInit, OnDestroy {
  private readonly api = inject(AttendanceApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly changesApi = inject(SessionChangesApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly today = inject(Clock).today();

  private readonly codeInput = viewChild<ElementRef<HTMLInputElement>>('codeInput');
  private readonly video = viewChild<ElementRef<HTMLVideoElement>>('video');

  protected readonly groups = signal<TodayGroup[]>([]);
  protected readonly groupId = signal<number | null>(null);
  protected readonly loadError = signal<string | null>(null);
  protected readonly shown = signal<Shown | null>(null);
  protected readonly recent = signal<Shown[]>([]);
  protected readonly presentCount = signal<number | null>(null);
  protected readonly camera = signal(false);
  protected readonly cameraError = signal<string | null>(null);
  private readonly groupName = computed(
    () => this.groups().find((r) => r.group.id === this.groupId())?.group.name ?? '',
  );

  private readonly queue: string[] = [];
  private working = false;
  private last: { code: string; at: number } | null = null;
  private stream: MediaStream | null = null;
  private frame = 0;
  private audio: AudioContext | null = null;

  ngOnInit(): void {
    forkJoin({
      groups: this.groupsApi.list(),
      // Only the order of the list depends on these: without them it follows the schedule.
      changes: this.changesApi.list(this.today, this.today).pipe(catchError(() => of([]))),
    }).subscribe({
      next: ({ groups, changes }) => {
        const now = new Date();
        const { ordered, current } = orderForToday(
          groups.filter((g) => g.isActive),
          this.today,
          now.getHours() * 60 + now.getMinutes(),
          changes,
        );
        this.groups.set(ordered);
        const asked = Number(this.route.snapshot.queryParamMap.get('group'));
        const chosen = ordered.find((r) => r.group.id === asked)?.group ?? current;
        if (chosen) {
          this.groupId.set(chosen.id);
          this.focusSoon();
        }
      },
      error: (error: unknown) => this.loadError.set(readApiFailure(error).general),
    });
  }

  ngOnDestroy(): void {
    this.stopCamera();
    void this.audio?.close();
  }

  protected time(value: string): string {
    return clockTime(value);
  }

  protected chooseGroup(value: string): void {
    const id = Number(value) || null;
    this.groupId.set(id);
    this.shown.set(null);
    this.presentCount.set(null);
    this.last = null;
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { group: id },
      replaceUrl: true,
    });
    this.focusSoon();
  }

  /** Scanners end the code with Enter (some with Tab). */
  protected onKey(event: KeyboardEvent): void {
    if (event.key !== 'Enter' && event.key !== 'Tab') {
      return;
    }
    event.preventDefault();
    const input = event.target as HTMLInputElement;
    const text = input.value;
    input.value = '';
    this.submit(text);
  }

  /** Keeps the box ready for the next card, unless the user moved to another control. */
  protected keepFocus(event: FocusEvent): void {
    if (event.relatedTarget === null) {
      this.focusSoon();
    }
  }

  /** One card read by the scanner or the camera, or a code typed by hand. */
  private submit(text: string): void {
    const code = cardDigits(text);
    if (!code || this.groupId() === null) {
      return;
    }
    const now = Date.now();
    if (this.last && this.last.code === code && now - this.last.at < repeatWindowMs) {
      return;
    }
    this.last = { code, at: now };
    this.queue.push(code);
    this.next();
  }

  private next(): void {
    const groupId = this.groupId();
    if (this.working || groupId === null) {
      return;
    }
    const code = this.queue.shift();
    if (code === undefined) {
      return;
    }
    this.working = true;
    this.api.scan(groupId, code).subscribe({
      next: (result) => {
        this.working = false;
        this.presentCount.set(result.presentCount);
        this.show(this.describe(result), toneOf(result.outcome));
        this.next();
      },
      error: (error: unknown) => {
        this.working = false;
        this.show(failureText(error), 'error');
        this.next();
      },
    });
  }

  private describe(result: ScanResult): string {
    const name = result.studentName ?? '';
    switch (result.outcome) {
      case 'Present':
        return `حاضر: ${name}`;
      case 'AlreadyPresent':
        return `${name} مسجَّل حاضرًا من قبل.`;
      case 'NotEnrolled':
        return `${name} غير مسجَّل في مجموعة ${this.groupName()}.`;
      case 'WrongGroup':
        return `هذا كارت ${name} لمجموعة ${result.cardGroupName ?? 'أخرى'}، وليس لمجموعة ${this.groupName()}.`;
      case 'StudentArchived':
        return `${name} مؤرشف، ولا يمكن تسجيل حضوره.`;
      case 'UnknownCard':
        return 'الكارت غير معروف. تأكد أنه كارت طالب في هذا السنتر.';
    }
  }

  private show(text: string, tone: Shown['tone']): void {
    const at = new Date().toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
    const item = { text, tone, at };
    this.shown.set(item);
    this.recent.update((list) => [item, ...list].slice(0, recentKept));
    this.beep(tone);
    this.focusSoon();
  }

  /** A short high tone for a recorded scan, a low double tone for a refusal. */
  private beep(tone: Shown['tone']): void {
    try {
      this.audio ??= new AudioContext();
      const notes = tone === 'error' ? [220, 0.12, 220] : [880];
      let start = this.audio.currentTime;
      for (const frequency of notes) {
        if (frequency < 1) {
          start += frequency;
          continue;
        }
        const osc = this.audio.createOscillator();
        const gain = this.audio.createGain();
        osc.frequency.value = frequency;
        gain.gain.value = 0.15;
        osc.connect(gain).connect(this.audio.destination);
        osc.start(start);
        osc.stop(start + 0.12);
        start += 0.12;
      }
    } catch {
      // No sound on this device; the message on screen is enough.
    }
  }

  private focusSoon(): void {
    setTimeout(() => {
      if (!this.camera()) {
        this.codeInput()?.nativeElement.focus();
      }
    });
  }

  protected async startCamera(): Promise<void> {
    this.cameraError.set(null);
    if (!navigator.mediaDevices?.getUserMedia) {
      this.cameraError.set('هذا الجهاز أو المتصفح لا يسمح باستخدام الكاميرا هنا.');
      return;
    }
    try {
      this.stream = await navigator.mediaDevices.getUserMedia({
        video: { facingMode: 'environment' },
        audio: false,
      });
    } catch {
      this.cameraError.set(
        'لم يُسمح باستخدام الكاميرا. اسمح بها من إعدادات المتصفح ثم حاول مرة أخرى.',
      );
      return;
    }
    const video = this.video()?.nativeElement;
    if (!video) {
      this.stopCamera();
      return;
    }
    video.srcObject = this.stream;
    await video.play().catch(() => undefined);
    this.camera.set(true);
    const { default: jsQR } = await import('jsqr');
    const canvas = document.createElement('canvas');
    const context = canvas.getContext('2d', { willReadFrequently: true });
    let lastRead = 0;
    const read = (time: number): void => {
      if (!this.camera()) {
        return;
      }
      // About six reads a second is plenty and spares the phone's battery.
      if (context && time - lastRead > 160 && video.videoWidth) {
        lastRead = time;
        canvas.width = video.videoWidth;
        canvas.height = video.videoHeight;
        context.drawImage(video, 0, 0);
        const image = context.getImageData(0, 0, canvas.width, canvas.height);
        const found = jsQR(image.data, image.width, image.height, {
          inversionAttempts: 'dontInvert',
        });
        if (found?.data) {
          this.submit(found.data);
        }
      }
      this.frame = requestAnimationFrame(read);
    };
    this.frame = requestAnimationFrame(read);
  }

  protected stopCamera(): void {
    cancelAnimationFrame(this.frame);
    this.stream?.getTracks().forEach((track) => track.stop());
    this.stream = null;
    const video = this.video()?.nativeElement;
    if (video) {
      video.srcObject = null;
    }
    if (this.camera()) {
      this.camera.set(false);
      this.focusSoon();
    }
  }
}

function toneOf(outcome: ScanOutcome): Shown['tone'] {
  return outcome === 'Present' ? 'success' : outcome === 'AlreadyPresent' ? 'info' : 'error';
}
