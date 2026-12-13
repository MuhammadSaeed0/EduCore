/** Shapes of the EduCore API (camelCase JSON). Amounts are in piasters. */

export interface Grade {
  id: number;
  name: string;
  sortOrder: number;
  isActive: boolean;
}

export interface Subject {
  id: number;
  name: string;
  isActive: boolean;
}

export interface Teacher {
  id: number;
  fullName: string;
  phone: string | null;
  notes: string | null;
  isActive: boolean;
}

export interface TeacherInput {
  fullName: string;
  phone: string | null;
  notes: string | null;
}

/** 0 = Sunday … 6 = Saturday (.NET DayOfWeek). */
export type DayOfWeek = 0 | 1 | 2 | 3 | 4 | 5 | 6;

export interface Schedule {
  day: DayOfWeek;
  /** "HH:mm:ss" */
  startTime: string;
  /** "HH:mm:ss" */
  endTime: string;
}

export interface Group {
  id: number;
  name: string;
  subjectId: number;
  subjectName: string;
  gradeId: number;
  gradeName: string;
  teacherId: number;
  teacherName: string;
  monthlyFeePiasters: number;
  isActive: boolean;
  activeStudents: number;
  schedules: Schedule[];
}

export interface GroupInput {
  name: string;
  subjectId: number;
  gradeId: number;
  teacherId: number;
  monthlyFeePiasters: number;
  schedules: Schedule[];
}

export interface GroupFilter {
  subjectId?: number | null;
  gradeId?: number | null;
  teacherId?: number | null;
  includeArchived?: boolean;
}

export interface Enrollment {
  id: number;
  studentId: number;
  studentName: string;
  studentPhone: string | null;
  /** "yyyy-MM-dd" */
  enrolledOn: string;
  leftOn: string | null;
}

export interface StaffUser {
  id: number;
  fullName: string;
  email: string | null;
  phone: string | null;
  roles: string[];
  isActive: boolean;
}
