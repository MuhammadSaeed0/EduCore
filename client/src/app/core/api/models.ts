/** Shapes of the EduCore API (camelCase JSON). Amounts are in piasters. */

import type { PlatformLevel } from '../auth.service';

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
  /** How many students it takes; null for no limit, absent for a teacher. */
  capacity?: number | null;
  /** How many students wait for a seat; absent for a teacher. */
  waiting?: number;
}

/** A student waiting for a seat in a full group; the list is in the order they came. */
export interface WaitingEntry {
  id: number;
  studentId: number;
  studentName: string;
  note: string | null;
  createdAtUtc: string;
  createdByName: string;
  /** The WhatsApp number of the family, null when there is none. */
  phone: string | null;
  /** The message telling the family that a seat is free. */
  text: string;
}

export interface GroupInput {
  name: string;
  subjectId: number;
  gradeId: number;
  teacherId: number;
  monthlyFeePiasters: number;
  capacity: number | null;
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

/** A staff account of the centre; `role` is 'Manager' or 'Employee'. */
export interface StaffUser {
  id: number;
  fullName: string;
  email: string | null;
  phone: string | null;
  role: string;
  isActive: boolean;
  /** What the account may do (permission keys); every key for a manager. */
  permissions: string[];
  /** For a manager: the centre's owner, a master manager or an ordinary one. Null for an employee. */
  level?: ManagerLevel | null;
  /** For an employee: the job title whose permissions they have, if any. */
  titleId?: number | null;
  titleName?: string | null;
}

/** How far a manager's say reaches: the owner and master managers also run the managers. */
export type ManagerLevel = 'owner' | 'master' | 'manager';

/** A job title for employees (an accountant, the front desk...) and what it may do. */
export interface StaffTitle {
  id: number;
  name: string;
  permissions: string[];
  /** How many accounts have it. */
  members: number;
}

export interface StaffDetailsInput {
  fullName: string;
  email: string | null;
  phone: string | null;
}

export interface NewStaffInput extends StaffDetailsInput {
  role: string;
  password: string;
  /** For an employee: a job title to start with. */
  titleId?: number | null;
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

/** Areas the audit trail can be filtered by. */
export type AuditArea =
  | 'payments'
  | 'charges'
  | 'books'
  | 'expenses'
  | 'payroll'
  | 'exams'
  | 'students'
  | 'settings'
  | 'platform';

/** One audit trail entry. `details` is a JSON object whose fields depend on the action. */
export interface AuditItem {
  id: number;
  createdAtUtc: string;
  actorName: string;
  byPlatform: boolean;
  action: string;
  entityType: string;
  entityRef: string | null;
  details: string | null;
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
  /** The group's session that day is cancelled: nothing can be recorded unless there is a make-up. */
  cancellation?: SessionChange | null;
  makeUp?: SessionChange | null;
}

/** A cancelled session (kind 1) or a one-off make-up session (kind 2) of a group. */
export interface SessionChange {
  id: number;
  groupId: number;
  groupName: string;
  /** "yyyy-MM-dd" */
  date: string;
  kind: 1 | 2;
  /** Why it was cancelled, or a note on the make-up. */
  reason: string | null;
  /** "HH:mm:ss"; make-ups only. */
  startTime: string | null;
  endTime: string | null;
  /** The cancelled date a make-up stands in for. */
  replacesDate: string | null;
  createdByName: string;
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

/** One student's fee for one group and month (amounts in piasters). */
export interface Charge {
  id: number;
  studentId: number;
  studentName: string;
  groupId: number;
  groupName: string;
  /** First day of the month, "yyyy-MM-dd". */
  month: string;
  amountPiasters: number;
  discountPiasters: number;
  discountReason: string | null;
  netPiasters: number;
  paidPiasters: number;
  remainingPiasters: number;
}

/** 0 = all, 1 = unpaid, 2 = paid (server enum values). */
export type ChargeStatusFilter = 0 | 1 | 2;

export interface ChargeQuery {
  /** "yyyy-MM" */
  month?: string | null;
  groupId?: number | null;
  studentId?: number | null;
  status?: ChargeStatusFilter;
  /** A name, or any part of the student's or guardian's phone. */
  search?: string | null;
  page?: number;
  pageSize?: number;
}

/** Totals over every charge the filters match, not only the page shown. Piasters. */
export interface ChargeSummary {
  charges: number;
  amountPiasters: number;
  discountPiasters: number;
  netPiasters: number;
  paidPiasters: number;
  remainingPiasters: number;
}

export interface ChargePage extends PagedResult<Charge> {
  summary: ChargeSummary;
}

export interface GenerateResult {
  month: string;
  created: number;
  alreadyExisting: number;
}

export interface Allocation {
  chargeId: number;
  groupId: number;
  groupName: string;
  month: string;
  amountPiasters: number;
  /** Given back so far out of this amount. */
  refundedPiasters: number;
  /** What the charge still owes now. */
  chargeRemainingPiasters: number;
}

/** Money given back out of a payment, for one of the months it paid. */
export interface Refund {
  id: number;
  chargeId: number;
  groupName: string;
  month: string;
  amountPiasters: number;
  /** "yyyy-MM-dd" */
  refundedOn: string;
  method: PaymentMethod;
  reason: string;
  recordedByName: string;
  createdAtUtc: string;
}

export interface RefundInput {
  chargeId: number;
  amountPiasters: number;
  refundedOn: string;
  reason: string;
  method: PaymentMethod;
  /** Write off whatever is then left of the charge, so nothing is owed for it. */
  discountRemainder: boolean;
}

/** 1 cash, 2 Vodafone Cash or another mobile wallet, 3 InstaPay, 4 bank transfer, 5 other. */
export type PaymentMethod = 1 | 2 | 3 | 4 | 5;

/** Received and given back by one method; every method is listed, unused ones as zero. */
export interface MethodLine {
  method: PaymentMethod;
  payments: number;
  amountPiasters: number;
  refundedPiasters: number;
}

export interface Payment {
  id: number;
  receiptNumber: number;
  studentId: number;
  studentName: string;
  amountPiasters: number;
  /** "yyyy-MM-dd" */
  paidOn: string;
  method: PaymentMethod;
  /** A transfer or wallet reference; never for cash. */
  reference: string | null;
  notes: string | null;
  recordedByName: string;
  createdAtUtc: string;
  isVoided: boolean;
  voidedAtUtc: string | null;
  voidedByName: string | null;
  voidReason: string | null;
  allocations: Allocation[];
  refundedPiasters: number;
  refunds: Refund[];
}

export interface PaymentListItem {
  id: number;
  receiptNumber: number;
  studentId: number;
  studentName: string;
  amountPiasters: number;
  paidOn: string;
  method: PaymentMethod;
  recordedByName: string;
  isVoided: boolean;
  refundedPiasters: number;
}

export interface PaymentQuery {
  studentId?: number | null;
  /** "yyyy-MM-dd" */
  from?: string | null;
  to?: string | null;
  includeVoided?: boolean;
  /** A receipt number, any part of the student's or guardian's phone, or a name. */
  search?: string | null;
  /** Only payments this user received. */
  recordedBy?: number | null;
  /** Only payments made this way. */
  method?: PaymentMethod | null;
  page?: number;
  pageSize?: number;
}

export interface PaymentRecorder {
  userId: number;
  name: string;
}

export interface PaymentPage extends PagedResult<PaymentListItem> {
  /** Received over every matching payment; voided receipts never count. Piasters. */
  amountPiasters: number;
  /** Who received payments in the period, whatever the other filters. */
  recorders: PaymentRecorder[];
  /** Given back out of those payments, whenever it was given back. */
  refundedPiasters: number;
}

export interface PaymentInput {
  studentId: number;
  /** null means today. */
  paidOn: string | null;
  notes: string | null;
  allocations: { chargeId: number; amountPiasters: number }[];
  method: PaymentMethod;
  /** Sent only for methods other than cash. */
  reference: string | null;
}

export interface StudentBalance {
  studentId: number;
  studentName: string;
  netPiasters: number;
  paidPiasters: number;
  /** Unpaid charges up to the current month. */
  duePiasters: number;
  /** Unpaid charges for later months. */
  upcomingPiasters: number;
  charges: Charge[];
  recentPayments: PaymentListItem[];
  /** Other students with the same guardian phone (at most 10, active first). */
  siblings: SiblingBalance[];
  /** More students share the guardian phone than are listed. */
  moreSiblings: boolean;
  /** What the student and the listed siblings owe up to the current month. */
  familyDuePiasters: number;
  /** How the centre's siblings discount sees the student; null when there is no rule. */
  siblingDiscount: SiblingDiscountNotice | null;
}

/** The centre's siblings discount; a null kind means there is none. */
export interface SiblingDiscountRule {
  kind: 'Percentage' | 'Fixed' | null;
  percentBasisPoints: number | null;
  amountPiasters: number | null;
  /** Every sibling gets it; otherwise from the second one on. */
  allSiblings: boolean;
}

export interface SiblingDiscountNotice {
  rule: SiblingDiscountRule;
  /** A charge made for this month would get the discount. */
  applies: boolean;
  /** A manager took the student out of the rule. */
  excluded: boolean;
  /** The other students counted as this one's siblings. */
  matched: { studentId: number; fullName: string }[];
}

export interface SiblingBalance {
  studentId: number;
  fullName: string;
  isActive: boolean;
  duePiasters: number;
}

export interface OverdueItem {
  studentId: number;
  studentName: string;
  phone: string | null;
  guardianPhone: string | null;
  gradeName: string;
  isActive: boolean;
  months: number;
  oldestMonth: string;
  remainingPiasters: number;
  thisMonthPiasters: number;
  oneMonthLatePiasters: number;
  twoMonthsLatePiasters: number;
  olderPiasters: number;
}

/** Owed for charges of one age: 0 this month, 1 last month, 2 two months ago, 3 older. */
export interface AgingBucket {
  age: number;
  students: number;
  amountPiasters: number;
}

export interface AgingSummary {
  month: string;
  students: number;
  remainingPiasters: number;
  buckets: AgingBucket[];
}

export interface MonthlyGroupLine {
  groupId: number;
  groupName: string;
  teacherId: number;
  teacherName: string;
  charges: number;
  amountPiasters: number;
  discountPiasters: number;
  netPiasters: number;
  collectedPiasters: number;
  remainingPiasters: number;
}

export interface MonthlyTeacherLine {
  teacherId: number;
  teacherName: string;
  groups: number;
  netPiasters: number;
  collectedPiasters: number;
  remainingPiasters: number;
}

/** Who took the day's payments. */
export interface DailyRecorderLine {
  userId: number;
  name: string;
  payments: number;
  amountPiasters: number;
}

export interface DailyReceipt {
  id: number;
  receiptNumber: number;
  studentId: number;
  studentName: string;
  amountPiasters: number;
  method: PaymentMethod;
  recordedByName: string;
  createdAtUtc: string;
  isVoided: boolean;
}

/** Money given back that day, whenever it had been paid. */
export interface DailyRefund {
  id: number;
  paymentId: number;
  receiptNumber: number;
  studentId: number;
  studentName: string;
  amountPiasters: number;
  method: PaymentMethod;
  reason: string;
  recordedByName: string;
  createdAtUtc: string;
}

/**
 * One day's cash by payment date, split by how it was paid so the cash in the drawer is clear. Expenses and teacher payouts are null unless the user is a
 * manager and the feature is on; the net subtracts only those shown.
 */
export interface DailyCashReport {
  date: string;
  receivedPiasters: number;
  payments: number;
  voidedPayments: number;
  /** Given back that day; everyone who opens the page sees it. */
  refundedPiasters: number;
  expensesPiasters: number | null;
  payoutsPiasters: number | null;
  netPiasters: number;
  methods: MethodLine[];
  recorders: DailyRecorderLine[];
  receipts: DailyReceipt[];
  refunds: DailyRefund[];
}

/** A student who may be the one being added: same name (spelling folded) or same own phone. */
export interface SimilarStudent {
  id: number;
  fullName: string;
  phone: string | null;
  gradeName: string;
  isActive: boolean;
  sameName: boolean;
  samePhone: boolean;
}

export interface ClosedMonth {
  /** "yyyy-MM-dd", the first day of the month. */
  month: string;
  closedAtUtc: string;
  closedByName: string;
}

/**
 * Closed months. Every day up to the end of `closedThrough` is locked. `nextToClose` is the only
 * month that can be closed next (null when it is not over yet, or when none is closed: then any
 * month up to `latestClosable` can be).
 */
export interface Books {
  closedThrough: string | null;
  nextToClose: string | null;
  latestClosable: string;
  closed: ClosedMonth[];
}

export interface MonthlyReport {
  month: string;
  charges: number;
  amountPiasters: number;
  discountPiasters: number;
  netPiasters: number;
  /** Paid towards this month's charges, whenever paid. */
  collectedPiasters: number;
  remainingPiasters: number;
  /** Payments dated in this month, whatever months they paid for. */
  cashReceivedPiasters: number;
  payments: number;
  voidedPayments: number;
  /** Given back in the month, whenever it had been paid. */
  refundedPiasters: number;
  /** The month's received money by how it was paid. */
  methods: MethodLine[];
  groups: MonthlyGroupLine[];
  teachers: MonthlyTeacherLine[];
}

/** The smallest plan with the feature: 1 = basic, 2 = full, 3 = standard. */
export type FeatureTier = 1 | 2 | 3;

export interface FeatureState {
  key: string;
  tier: FeatureTier;
  /** False while the feature is planned but not built yet. */
  isAvailable: boolean;
  inPlan: boolean;
  isEnabled: boolean;
  /** Switched by platform admins only. */
  platformOnly: boolean;
}

export interface CentreFeatures {
  planCode: string;
  planName: string;
  features: FeatureState[];
}

/** 1 = active, 2 = suspended. */
export type CentreStatus = 1 | 2;

export interface PlatformPlan {
  id: number;
  code: string;
  name: string;
}

export interface PlatformCentreSummary {
  id: number;
  slug: string;
  name: string;
  status: CentreStatus;
  planCode: string;
  planName: string;
  primaryHostName: string | null;
  /** Every limit kind, in the limits tab's order, with what the centre uses of it. */
  limits: CentreLimitUsage[];
  /** The centre's own latest recorded action (not the platform's); null when none yet. */
  lastActivityUtc: string | null;
  /** Where the centre stands with the platform today. */
  subscription: { state: SubscriptionState; daysLeft: number | null };
}

/** What a centre uses of one limit; `value` is null while unlimited. */
export interface CentreLimitUsage {
  key: string;
  name: string;
  usage: number;
  value: number | null;
}

export interface PlatformDomain {
  id: number;
  hostName: string;
  isPrimary: boolean;
}

export interface PlatformManager {
  id: number;
  fullName: string;
  email: string | null;
  phone: string | null;
  isActive: boolean;
  /** The centre's first manager: only they make master managers. */
  isOwner?: boolean;
}

export interface PlatformCentre {
  id: number;
  slug: string;
  name: string;
  phone: string | null;
  address: string | null;
  currency: string;
  status: CentreStatus;
  planId: number;
  planCode: string;
  planName: string;
  /** From before the plans had limits: keeps the features it had, on every plan, without caps. */
  isEarlyCentre: boolean;
  domains: PlatformDomain[];
  managers: PlatformManager[];
  createdAtUtc: string;
  updatedAtUtc: string | null;
}

export interface NewPlatformCentre {
  slug: string;
  name: string;
  phone: string | null;
  address: string | null;
  hostName: string;
  planId: number;
}

export interface PlatformCentreInput {
  name: string;
  phone: string | null;
  address: string | null;
}

/** An edited manager. The password is reset on its own (see {@link TemporaryPassword}). */
export interface PlatformManagerInput {
  fullName: string;
  email: string | null;
  phone: string | null;
}

/** A password the server made for someone: answered once, to whoever reset it, and never again. */
export interface TemporaryPassword {
  password: string;
}

/** A platform account (no centre), as the platform's accounts page lists it. */
export interface PlatformAccount {
  id: number;
  fullName: string;
  email: string | null;
  level: PlatformLevel;
  isActive: boolean;
  createdAtUtc: string;
}

/** The levels an account can be given: the owner is the platform's first account. */
export type AssignablePlatformLevel = Exclude<PlatformLevel, 'owner'>;

export interface NewPlatformAccount {
  fullName: string;
  email: string;
  password: string;
  level: AssignablePlatformLevel;
}

export interface PlatformAccountInput {
  fullName: string;
  email: string;
  level: AssignablePlatformLevel;
}

export interface NewPlatformManager {
  fullName: string;
  email: string | null;
  phone: string | null;
  password: string;
}

/** A charge still owed (up to the current month) on a family statement. */
export interface StatementLine {
  chargeId: number;
  groupName: string;
  month: string;
  netPiasters: number;
  paidPiasters: number;
  remainingPiasters: number;
}

export interface FamilyMember {
  studentId: number;
  fullName: string;
  isActive: boolean;
  lines: StatementLine[];
  duePiasters: number;
}

/** What a family owes up to this month: the student first, then the siblings. */
export interface FamilyStatement {
  date: string;
  month: string;
  guardianName: string | null;
  guardianPhone: string | null;
  members: FamilyMember[];
  moreSiblings: boolean;
  duePiasters: number;
}

/** One attendance card: a student in one group. The code is drawn as a QR. */
export interface StudentCard {
  studentId: number;
  fullName: string;
  gradeName: string | null;
  groupId: number;
  groupName: string;
  subjectName: string;
  /** The student's number and the group's number, as "15-3". */
  code: string;
}

export type ScanOutcome =
  'Present' | 'AlreadyPresent' | 'UnknownCard' | 'StudentArchived' | 'WrongGroup' | 'NotEnrolled';

/** One card read at the door; the student is absent for an unknown card. */
export interface ScanResult {
  outcome: ScanOutcome;
  studentId: number | null;
  studentName: string | null;
  /** Students marked present in the group's session today. */
  presentCount: number;
  /** For a card of another group: that group's name. */
  cardGroupName?: string | null;
}

/** A student's absences in one group in the month. */
export interface AbsenceGroup {
  groupId: number;
  groupName: string;
  absent: number;
  excused: number;
  /** Most sessions in a row absent without an excuse. */
  longestRun: number;
}

/** A student who missed sessions in the month, in the active groups they are still in. */
export interface AbsenceRow {
  studentId: number;
  fullName: string;
  gradeName: string;
  guardianName: string | null;
  guardianPhone: string | null;
  phone: string | null;
  /** Without an excuse. */
  absent: number;
  excused: number;
  longestRun: number;
  /** At least `consecutive` unexcused absences in a row in one group. */
  consecutive: boolean;
  /** "yyyy-MM-dd": the last day attended, up to the month's end. */
  lastPresentOn: string | null;
  groups: AbsenceGroup[];
}

export interface AbsenceReport {
  /** "yyyy-MM-01" */
  month: string;
  minAbsences: number;
  consecutive: number;
  items: AbsenceRow[];
}

export interface AbsenceQuery {
  /** "yyyy-MM" */
  month: string;
  groupId: number | null;
  minAbsences: number;
  consecutiveOnly: boolean;
  /** Absences in a row that raise the flag; the server's own number (2) unless given. */
  consecutive?: number;
}

/** The student's sessions in one group in the month. */
export interface ReportAttendance {
  groupId: number;
  groupName: string;
  present: number;
  absent: number;
  excused: number;
}

/** An exam held in the month; the average is over the students who sat it. */
export interface ReportExam {
  examId: number;
  groupName: string;
  title: string;
  heldOn: string;
  maxScore: number;
  score: number | null;
  isAbsent: boolean;
  average: number | null;
}

export interface ReportCharge {
  chargeId: number;
  groupName: string;
  netPiasters: number;
  paidPiasters: number;
  remainingPiasters: number;
}

export interface ReportMoney {
  lines: ReportCharge[];
  duePiasters: number;
  paidPiasters: number;
  remainingPiasters: number;
  /** Still owed for months before this one. */
  arrearsPiasters: number;
}

/** One student's month for the guardian; a section is null when its feature is off. */
export interface StudentMonthlyReport {
  studentId: number;
  fullName: string;
  gradeName: string;
  guardianName: string | null;
  /** "yyyy-MM-01" */
  month: string;
  attendance: ReportAttendance[] | null;
  exams: ReportExam[] | null;
  money: ReportMoney | null;
}

/** The guardian's report as a link shows it: the same, without the ids of anything. */
export interface SharedReport extends Omit<
  StudentMonthlyReport,
  'studentId' | 'attendance' | 'exams' | 'money'
> {
  attendance: Omit<ReportAttendance, 'groupId'>[] | null;
  exams: Omit<ReportExam, 'examId'>[] | null;
  money: (Omit<ReportMoney, 'lines'> & { lines: Omit<ReportCharge, 'chargeId'>[] }) | null;
}

/** Where a centre stands with the platform: 0 none, 1 active, 2 ending soon, 3 expired, 4 upcoming. */
export type SubscriptionState = 0 | 1 | 2 | 3 | 4;

/** One centre on the platform's billing page. */
export interface CentreBillingRow {
  centreId: number;
  slug: string;
  name: string;
  status: CentreStatus;
  planCode: string;
  state: SubscriptionState;
  periodPlanCode: string | null;
  periodPricePiasters: number | null;
  /** "yyyy-MM-dd": the last day covered, through periods that follow on without a gap. */
  coveredUntil: string | null;
  /** From today to coveredUntil; negative once expired. */
  daysLeft: number | null;
  /** Every period started so far less every payment; below zero, paid ahead. */
  owedPiasters: number;
  lastPaymentOn: string | null;
  lastPaymentPiasters: number | null;
}

export interface BillingOverview {
  today: string;
  receivedThisMonthPiasters: number;
  renewalsDue: number;
  renewalsDuePiasters: number;
  centres: CentreBillingRow[];
}

export interface SubscriptionPeriod {
  id: number;
  planId: number;
  planCode: string;
  pricePiasters: number;
  startsOn: string;
  endsOn: string;
  notes: string | null;
}

export interface CentrePlatformPayment {
  id: number;
  amountPiasters: number;
  paidOn: string;
  method: PaymentMethod;
  reference: string | null;
  notes: string | null;
  recordedByName: string;
}

/** The period that would renew a centre: the last one again, from the day after it ends. */
export interface RenewalOffer {
  planId: number;
  planCode: string;
  pricePiasters: number;
  startsOn: string;
  endsOn: string;
  /** The length in whole months; null when it is not, and `days` is then the length. */
  months: number | null;
  days: number;
}

export interface CentreBilling {
  summary: CentreBillingRow;
  /** Null until the centre has a period. */
  renewal: RenewalOffer | null;
  periods: SubscriptionPeriod[];
  payments: CentrePlatformPayment[];
}

export interface SubscriptionPeriodInput {
  planId: number | null;
  pricePiasters: number | null;
  startsOn: string;
  endsOn: string;
  notes: string | null;
}

export interface CentrePlatformPaymentInput {
  amountPiasters: number | null;
  paidOn: string;
  method: PaymentMethod;
  reference: string | null;
  notes: string | null;
}

/** What a centre is given for a payment it made to the platform. */
export interface CentreReceipt {
  number: number;
  issuerName: string | null;
  centreName: string;
  centrePhone: string | null;
  centreAddress: string | null;
  amountPiasters: number;
  paidOn: string;
  method: PaymentMethod;
  reference: string | null;
  recordedByName: string;
  /** The periods the payment went to, oldest first, and how much of it. */
  periods: {
    planCode: string;
    startsOn: string;
    endsOn: string;
    pricePiasters: number;
    amountPiasters: number;
  }[];
  /** What is left of it once every recorded period is paid. */
  aheadPiasters: number;
}

/** A renewal reminder ready to open in WhatsApp. */
export interface RenewalReminder {
  phone: string;
  text: string;
  managerName: string;
}

export interface BillingSettingsInput {
  issuerName: string | null;
  /** Blank goes back to the default wording. */
  template: string;
}

/** The name on centres' receipts and the wording of the renewal reminder. */
export interface BillingSettings {
  issuerName: string | null;
  template: string;
  isDefault: boolean;
  defaultTemplate: string;
  placeholders: string[];
}
