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

export interface StudentListItem {
  id: number;
  fullName: string;
  phone: string | null;
  gradeId: number;
  gradeName: string;
  guardianName: string | null;
  guardianPhone: string | null;
  isActive: boolean;
  activeGroups: number;
}

export interface StudentEnrollment {
  id: number;
  groupId: number;
  groupName: string;
  /** "yyyy-MM-dd" */
  enrolledOn: string;
  leftOn: string | null;
}

export interface Student {
  id: number;
  fullName: string;
  phone: string | null;
  gradeId: number;
  gradeName: string;
  guardianName: string | null;
  guardianPhone: string | null;
  guardianRelation: string | null;
  school: string | null;
  notes: string | null;
  /** "yyyy-MM-dd" */
  joinedOn: string;
  isActive: boolean;
  enrollments: StudentEnrollment[];
}

export interface StudentInput {
  fullName: string;
  phone: string | null;
  gradeId: number;
  guardianName: string | null;
  guardianPhone: string | null;
  guardianRelation: string | null;
  school: string | null;
  notes: string | null;
  /** "yyyy-MM-dd"; null keeps the current date (or today for a new student). */
  joinedOn: string | null;
}

export interface StudentQuery {
  search?: string;
  gradeId?: number | null;
  groupId?: number | null;
  includeArchived?: boolean;
  page?: number;
  pageSize?: number;
}

export interface PagedResult<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/** 1 = present, 2 = absent, 3 = excused (server enum values). */
export type AttendanceStatus = 1 | 2 | 3;

export interface AttendanceRow {
  studentId: number;
  studentName: string;
  studentPhone: string | null;
  /** null until the student is recorded on this sheet. */
  status: AttendanceStatus | null;
}

/** A group's attendance sheet for one day; `exists` is false until it is first saved. */
export interface SessionSheet {
  groupId: number;
  groupName: string;
  /** "yyyy-MM-dd" */
  date: string;
  exists: boolean;
  notes: string | null;
  students: AttendanceRow[];
}

export interface SessionSummary {
  id: number;
  /** "yyyy-MM-dd" */
  date: string;
  present: number;
  absent: number;
  excused: number;
  notes: string | null;
}

export interface SessionInput {
  notes: string | null;
  records: { studentId: number; status: AttendanceStatus }[];
}

export interface StudentAttendanceItem {
  sessionId: number;
  groupId: number;
  groupName: string;
  /** "yyyy-MM-dd" */
  date: string;
  status: AttendanceStatus;
}
