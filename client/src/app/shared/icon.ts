import { Component, computed, input } from '@angular/core';

/**
 * Line icons drawn for this app on a 24 px grid (1.5 stroke, round ends); no icon package.
 * Each icon is one or more SVG path strings.
 */
const icons = {
  home: ['M4 10.5 12 4l8 6.5', 'M6 9v10h12V9', 'M10 19v-5h4v5'],
  students: [
    'M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7Z',
    'M3 20c0-3.3 2.7-5.5 6-5.5s6 2.2 6 5.5',
    'M16 4.3a3.5 3.5 0 0 1 0 6.4',
    'M18 14.8c1.8.7 3 2.6 3 5.2',
  ],
  groups: ['M12 3 3 7.5l9 4.5 9-4.5L12 3Z', 'm3 12 9 4.5 9-4.5', 'm3 16.5 9 4.5 9-4.5'],
  timetable: ['M4 5h16v15H4z', 'M4 9.5h16', 'M8 3v4', 'M16 3v4', 'M10 9.5V20', 'M4 14.5h16'],
  teacher: ['M12 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8Z', 'M4 21c0-4 3.6-6.5 8-6.5s8 2.5 8 6.5'],
  charges: ['M3 6.5h18v11H3z', 'M3 10h18', 'M7 14.5h4'],
  payments: ['M6 3h12v18l-3-2-3 2-3-2-3 2V3Z', 'M9 8h6', 'M9 12h6', 'M9 16h3'],
  reports: ['M4 20h16', 'M7 16v-5', 'M12 16V6', 'M17 16v-8'],
  exams: ['M8 4h8v3H8z', 'M6 5.5H5v15h14v-15h-1', 'm9 13.5 2 2 4-4'],
  payroll: [
    'M3 7h18v10H3z',
    'M12 14.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5Z',
    'M6 10v4',
    'M18 10v4',
  ],
  expenses: ['M4 6h16v12H4z', 'M4 10h16', 'M14 14.5h3'],
  staff: ['M12 3 5 6v5c0 4.5 3 8 7 10 4-2 7-5.5 7-10V6l-7-3Z', 'm9 12 2 2 4-4'],
  audit: ['M9 6h11', 'M9 12h11', 'M9 18h11', 'M4.5 6h.01', 'M4.5 12h.01', 'M4.5 18h.01'],
  settings: [
    'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6Z',
    'M19 12a7 7 0 0 0-.1-1.2l2-1.6-2-3.4-2.4 1a7 7 0 0 0-2-1.2L14 3h-4l-.5 2.6a7 7 0 0 0-2 1.2l-2.4-1-2 3.4 2 1.6a7 7 0 0 0 0 2.4l-2 1.6 2 3.4 2.4-1a7 7 0 0 0 2 1.2L10 21h4l.5-2.6a7 7 0 0 0 2-1.2l2.4 1 2-3.4-2-1.6c.1-.4.1-.8.1-1.2Z',
  ],
  centres: ['M4 21V8l8-5 8 5v13', 'M9 21v-6h6v6', 'M3 21h18'],
  key: ['M8 15a4 4 0 1 0 0-8 4 4 0 0 0 0 8Z', 'M11 11h10', 'M18 11v3', 'M15 11v2'],
  logout: ['M14 4h5v16h-5', 'M10 8l-4 4 4 4', 'M6 12h10'],
  scan: ['M4 9V4h5', 'M15 4h5v5', 'M20 15v5h-5', 'M9 20H4v-5', 'M7 12h10'],
  check: ['m5 12.5 4.5 4.5L19 7'],
  calendar: ['M4 6h16v14H4z', 'M4 10h16', 'M8 3.5v4', 'M16 3.5v4'],
  bell: ['M6 16.5V11a6 6 0 0 1 12 0v5.5l1.5 2h-15l1.5-2Z', 'M10 21h4'],
  more: ['M4 7h16', 'M4 12h16', 'M4 17h16'],
} satisfies Record<string, string[]>;

export type IconName = keyof typeof icons;

@Component({
  selector: 'app-icon',
  template: `
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.5"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      @for (d of paths(); track $index) {
        <path [attr.d]="d" />
      }
    </svg>
  `,
  host: { class: 'icon' },
})
export class IconComponent {
  readonly name = input.required<IconName>();
  protected readonly paths = computed(() => icons[this.name()]);
}
