// Mirrors the backend DTOs (backend/src/CourseScheduling.Api/Features/**). Enums are serialised as strings.

export type TeachingDay = 'Saturday' | 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday'
export type TermType = 'Fall' | 'Spring' | 'Summer'
export type SessionType = 'Lecture' | 'Tutorial' | 'Lab'
export type RoomType = 'Lecture' | 'Lab'
export type StaffRole = 'Doctor' | 'TeachingAssistant'
export type EmploymentType = 'FullTime' | 'PartTime'
/** R-STF-17: NotSet = no days; Provisional = from evidence such as the timetable, warns only; Confirmed = agreed, blocks new sessions on other days. */
export type AvailabilityStatus = 'NotSet' | 'Provisional' | 'Confirmed'
export type Participation = 'Whole' | 'Part'
export type IssueSeverity = 'Conflict' | 'Warning' | 'Info'
/** Confirmed room, Tba (no room on purpose, R-ROOM-07) or NeedsReview (provisional room, R-ROOM-08). */
export type RoomAssignment = 'Confirmed' | 'Tba' | 'NeedsReview'
export type SlotStatus = 'Available' | 'Warning' | 'Conflict'

export const DAYS: TeachingDay[] = ['Saturday', 'Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday']
export const PERIODS = [1, 2, 3, 4, 5, 6, 7]
export const NEWCOMERS_LEVEL = 0
export const LEVELS = [1, 2, 3, 4]
export const ALL_LEVELS = [NEWCOMERS_LEVEL, ...LEVELS]
export const levelsForTerm = (termType?: TermType | null): number[] => (termType === 'Spring' ? ALL_LEVELS : LEVELS)
export const levelLabel = (level: number): string => (level === NEWCOMERS_LEVEL ? 'Newcomers' : `Level ${level}`)
export const levelShortLabel = (level: number): string => (level === NEWCOMERS_LEVEL ? 'Newcomers' : `L${level}`)
export const SESSION_TYPES: SessionType[] = ['Lecture', 'Tutorial', 'Lab']

/**
 * Teaching components (R-CRS-08): which session types a course has. The course is the single source of truth; the backend
 * sends them on the course and on each offering, and everything here reads them from there. Lecture is always included.
 */
export const COMPONENT_LABEL: Record<SessionType, string> = { Lecture: 'Lecture', Tutorial: 'Tutorial / Section', Lab: 'Lab' }
/** The components a course may add on top of its Lecture. */
export const OPTIONAL_COMPONENTS: SessionType[] = ['Tutorial', 'Lab']
/** The session types a course or offering has, in the fixed order Lecture, Tutorial, Lab (all of them if none were sent). */
export const typesOffered = (source: { components?: SessionType[] }): SessionType[] =>
  source.components ? SESSION_TYPES.filter((t) => source.components!.includes(t)) : SESSION_TYPES
export const TERM_TYPES: TermType[] = ['Fall', 'Spring', 'Summer']

export interface Term {
  id: number
  academicYearId: number
  academicYearLabel: string
  type: TermType
  label: string
  maxPeriodsPerSession: number
}

export interface AcademicYear {
  id: number
  startYear: number
  label: string
  terms: Term[]
}

/** parentSpecializationId is null for a top-level specialization, or the Specialization this one is a sub-track of. */
export interface Specialization {
  id: number
  programId: number
  name: string
  isActive: boolean
  parentSpecializationId: number | null
  /** The Department row it was created in; it applies to that Department's copies at higher Levels too. */
  sectionId: number
  /** Lowest Level where it can be used; it stays available at every higher Level. */
  minimumLevel: number
}

/** Mirror of the backend's SchedulingRules.IsSpecializationAvailableAt. */
export const specializationAvailableAt = (s: Pick<Specialization, 'minimumLevel'>, level: number) => level >= s.minimumLevel

export interface Program {
  id: number
  name: string
  isActive: boolean
  specializations: Specialization[]
}

export interface Course {
  id: number
  code: string
  name: string
  isActive: boolean
  /** How many periods one lecture of this course lasts (R-SES-12): 1 = 50 min, 2 = 100 min, 3 = 150 min… */
  lecturePeriods: number
  /** Which session types the course has (always includes Lecture). */
  components: SessionType[]
}

/** What switching components off would leave behind: the saved sessions of those types, per term (nothing is deleted). */
export interface ComponentImpact {
  removed: SessionType[]
  items: { type: SessionType; termId: number; termLabel: string; sessions: number }[]
  totalSessions: number
  needsAcknowledgement: boolean
}

export interface CourseImportItem {
  rowNumber: number
  code: string | null
  name: string | null
  message: string
  status: 'Imported' | 'AlreadyExists' | 'DuplicateInFile' | 'ValidationError'
}

export interface CourseImportResult {
  importedCount: number
  skippedCount: number
  errorCount: number
  imported: CourseImportItem[]
  skipped: CourseImportItem[]
  errors: CourseImportItem[]
}

export interface Room {
  id: number
  code: string
  type: RoomType
  isActive: boolean
}

export interface Staff {
  id: number
  email: string | null
  fullName: string
  role: StaffRole
  employmentType: EmploymentType
  isActive: boolean
  sessionAssignments: number
  availabilityStatus: AvailabilityStatus
  /** Week order; empty when the status is NotSet. */
  availableDays: TeachingDay[]
}

export type StaffImportRowStatus = 'New' | 'Duplicate' | 'DuplicateInFile' | 'Invalid'

export interface StaffImportRow {
  rowNumber: number
  status: StaffImportRowStatus
  message: string | null
  email: string | null
  fullName: string | null
  role: StaffRole | null
  employmentType: EmploymentType | null
  isActive: boolean | null
  existingStaffId: number | null
  existingFullName: string | null
  existingRole: StaffRole | null
  existingEmploymentType: EmploymentType | null
  existingIsActive: boolean | null
}

export interface StaffImportPreviewResult {
  newCount: number
  duplicateCount: number
  invalidCount: number
  rows: StaffImportRow[]
}

export type StaffImportAction = 'Create' | 'Update' | 'Skip'

export interface StaffImportCommitRow {
  rowNumber: number
  email: string | null
  fullName: string
  role: StaffRole
  employmentType: EmploymentType
  isActive: boolean
  action: StaffImportAction
}

export interface StaffImportResultItem {
  rowNumber: number
  email: string | null
  fullName: string | null
  message: string
}

export interface StaffImportCommitResult {
  createdCount: number
  updatedCount: number
  skippedCount: number
  errorCount: number
  created: StaffImportResultItem[]
  updated: StaffImportResultItem[]
  skipped: StaffImportResultItem[]
  errors: StaffImportResultItem[]
}

/** The mandatory container directly under a Level (Level → Section → optional Specialization tag per Group). */
export interface Section {
  id: number
  academicYearId: number
  name: string
  programId: number
  programName: string
  level: number
  groupCount: number
  /** Only on a create response: higher Levels that got a linked copy, and those skipped (Direct-Groups mode). */
  alsoCreatedAtLevels?: number[]
  skippedLevels?: number[]
}

export interface Group {
  id: number
  academicYearId: number
  name: string
  programId: number | null
  programName: string | null
  specializationId: number | null
  specializationName: string | null
  level: number | null
  sectionId: number | null
  sectionName: string | null
  studentCount: number | null
  isArchived: boolean
  displayName: string
  sessionCount: number
}

/**
 * programId/programName are null when the course is common to every Program at this Level (R-ACAD-09).
 * sectionId/sectionName ("Department") optionally narrow the audience within the Program; independent of
 * Specialization — a Department has no structural link to a Specialization (2026-10-03 addition).
 */
export interface Audience {
  id: number
  programId: number | null
  programName: string | null
  specializationId: number | null
  specializationName: string | null
  sectionId: number | null
  sectionName: string | null
  level: number | null
}

export interface OfferingStaff {
  id: number
  staffId: number
  fullName: string
  email: string | null
  role: StaffRole
  isPrimaryDoctor: boolean
  isActive: boolean
  /** What this person teaches on the offering: Lecture for a Doctor; Tutorial and/or Lab for a TA (R-STF-18). */
  components: SessionType[]
  /** The Groups this person is responsible for (R-STF-19): they are the default staff of a session for those groups. A TA has at most one. */
  groupIds?: number[]
}

/** A course's staff for one academic year (R-STF-18): defaults for that year's offerings, never the offering's own staff. */
export interface YearStaff {
  id: number
  staffId: number
  fullName: string
  email: string | null
  role: StaffRole
  isPrimaryDoctor: boolean
  components: SessionType[]
  isActive: boolean
  /** The Groups of this academic year the person is responsible for (R-STF-19). A TA has at most one; a Doctor any number. */
  groupIds?: number[]
}

/** A person the existing records identify but whose role on the course they do not settle. `suggested` is a hint, never applied. */
export interface PendingStaff {
  staffId: number
  fullName: string
  role: StaffRole
  isActive: boolean
  reason: string
  suggested: SessionType[] | null
}

/**
 * A course's staff for one academic year, read from what is actually stored. `source` is `saved` (the year's yearly staff) or
 * `recognized` (worked out from the year's offerings and sessions, not saved yet). `status` is `saved`, `ready` (recognised and fully
 * settled) or `review` (something is left for a person: `pending` people and/or primary Doctors the records disagree on; no primary at all is valid).
 */
export interface CourseYearStaff {
  courseId: number
  courseCode: string
  courseName: string
  source: 'saved' | 'recognized'
  status: 'saved' | 'ready' | 'review'
  staff: YearStaff[]
  pending: PendingStaff[]
  primaryCandidates: { staffId: number; fullName: string }[] | null
  primaryReason: string | null
  /** The terms whose offerings the staff were found on (recognised staff only). */
  terms: string[]
}

export interface SaveRecognizedResult {
  saved: { courseId: number; courseCode: string; people: number; leftOutInactive: string[] }[]
  leftOut: { courseId: number; courseCode: string; reason: string }[]
}

/** What bringing a year's staff into one existing offering adds (nobody is removed or changed). */
export interface OfferingSync {
  offeringId: number
  termId: number
  termLabel: string
  added: string[]
  alreadyThere: string[]
  differs: { name: string; offeringHas: SessionType[]; yearHas: SessionType[] }[]
  skipped: { name: string; reason: string }[]
  inSync: boolean
  applied: boolean
  /** R-STF-19: sessions that were still TBA and got their Group's staff, and the ones that stayed TBA (with the reason). */
  sessionsFilled?: number
  sessionsLeftTba?: string[] | null
}

/** Saving a course's yearly staff while a term is selected also adds the missing people to that term's offering, in one request. */
export interface SaveToTermResult {
  staff: YearStaff[]
  termLabel: string
  /** What happened to the course's offering in the selected term (none when the course is not offered in it yet). */
  offerings: OfferingSync[]
}

/**
 * One course when reusing an earlier term's staff. `new`: people would be added. `same`: nothing to add. `skipped`: nobody could be
 * added (see `skipped`). `noSource` / `noStaff` / `differentAudience`: not matched safely (see `reason`). `notOffered`: ran in the
 * earlier term but is not offered in this one yet.
 */
export type ReuseStatus = 'new' | 'same' | 'skipped' | 'noSource' | 'noStaff' | 'differentAudience' | 'notOffered'

export interface ReuseRow {
  courseId: number
  courseCode: string
  courseName: string
  offeringId: number | null
  sourceOfferingId: number | null
  status: ReuseStatus
  reason: string | null
  toAdd: { staffId: number; fullName: string; role: StaffRole; isPrimaryDoctor: boolean; components: SessionType[] }[]
  alreadyThere: string[]
  differs: { name: string; offeringHas: SessionType[]; yearHas: SessionType[] }[]
  skipped: { name: string; reason: string }[]
  /** Identifies exactly what would be added; sent back to apply it, so only what was reviewed is written. */
  planCode: string | null
}

export interface ReusePreview {
  sourceTermId: number
  sourceTermLabel: string
  targetTermId: number
  targetTermLabel: string
  rows: ReuseRow[]
}

export interface ReuseResult {
  sourceTermLabel: string
  targetTermLabel: string
  applied: { courseId: number; courseCode: string; added: string[]; skipped: { name: string; reason: string }[] }[]
}

export type CopyStatus = 'new' | 'same' | 'update' | 'skipped' | 'review'
export type CopyMode = 'skip' | 'fill' | 'overwrite'

export interface CopyRow {
  courseId: number
  courseCode: string
  courseName: string
  status: CopyStatus
  sourceKind: string
  targetKind: string
  reviewReason: string | null
  source: YearStaff[]
  target: YearStaff[]
  targetPending: PendingStaff[]
  missing: YearStaff[]
  differs: { source: YearStaff; target: YearStaff }[]
  extra: YearStaff[]
  /** The target's staff after "fill only what is missing" (null when it would change nothing). */
  afterFill: YearStaff[] | null
  fillBlocked: string | null
  /** The target's staff after "overwrite" (null when it would change nothing). */
  afterOverwrite: YearStaff[] | null
  skipped: { name: string; reason: string }[]
}

export interface CopyPreview {
  sourceYearId: number
  sourceYearLabel: string
  targetYearId: number
  targetYearLabel: string
  rows: CopyRow[]
}

export interface CopyResult {
  mode: CopyMode
  added: number
  filled: number
  peopleAdded: number
  replaced: number
  same: number
  skipped: number
  review: number
  keptExisting: number
  fillBlocked: number
}

export interface Offering {
  id: number
  termId: number
  courseId: number
  courseCode: string
  courseName: string
  audiences: Audience[]
  staff: OfferingStaff[]
  scheduledSessions: { lecture: number; tutorial: number; lab: number }
  /** The course's lecture length in periods (set on the Course). */
  lecturePeriods: number
  /** The course's teaching components: only these session types get To-Schedule cards. */
  components: SessionType[]
}

export interface SchedulingIssue {
  severity: IssueSeverity
  code: string
  ruleId: string
  message: string
  relatedSessionIds: number[]
}

export interface SessionGroup {
  groupId: number
  name: string
  displayName: string
  programId: number | null
  specializationId: number | null
  level: number | null
  participation: Participation
  partStudentCount: number | null
}

export interface SessionStaff {
  offeringStaffId: number
  staffId: number
  fullName: string
  role: StaffRole
  isActive: boolean
}

export interface Session {
  id: number
  offeringId: number
  courseId: number
  courseCode: string
  courseName: string
  type: SessionType
  isOnline: boolean
  day: TeachingDay
  startPeriod: number
  periodCount: number
  roomId: number | null
  roomCode: string | null
  roomStatus: RoomAssignment
  splitLabel: string | null
  groups: SessionGroup[]
  staff: SessionStaff[]
  isStaffPending: boolean
  issues: SchedulingIssue[]
  /** Lecture Splitting: the lecture of a split plan this session belongs to, or null/absent. */
  lectureBatch?: SessionLectureBatch | null
}

export interface Timetable {
  term: Term
  sessions: Session[]
}

export interface SessionGroupInput {
  groupId: number
  participation: Participation
  partStudentCount: number | null
}

export interface SessionDraft {
  offeringId: number
  type: SessionType
  isOnline: boolean
  day: TeachingDay | null
  startPeriod: number | null
  periodCount: number
  roomId: number | null
  splitLabel: string | null
  groups: SessionGroupInput[]
  offeringStaffIds: number[]
  /** Defaults to Confirmed. Tba sends no room; NeedsReview keeps the room but flags it. */
  roomStatus?: RoomAssignment
  /** Lecture Splitting: set when a NEW session is created from a lecture batch. On an edit leave it out: the link then stays as it is. */
  lectureBatchId?: number | null
}

export interface StaffOption {
  offeringStaffId: number
  staffId: number
  fullName: string
  role: StaffRole
  isPrimaryDoctor: boolean
  isActive: boolean
  canTeachType: boolean
  isBusy: boolean
  employmentType: EmploymentType
  availabilityStatus: AvailabilityStatus
  availableDays: TeachingDay[]
}

export interface PlacementCheck {
  isAllowed: boolean
  issues: SchedulingIssue[]
  availableRooms: { id: number; code: string; type: RoomType }[]
  staffOptions: StaffOption[]
}

export interface SlotAvailability {
  day: TeachingDay
  startPeriod: number
  status: SlotStatus
  freeRoomCount: number
  issues: SchedulingIssue[]
}

export const roleLabel = (role: StaffRole) => (role === 'Doctor' ? 'Doctor' : 'TA')

export const employmentTypeLabel = (type: EmploymentType) => (type === 'FullTime' ? 'Full-time' : 'Part-time')

export const canTeach = (role: StaffRole, type: SessionType) =>
  role === 'Doctor' ? type === 'Lecture' : type === 'Tutorial' || type === 'Lab'

/** R-SES-12: a lab is always 2 periods (100 min), a tutorial 1 period (50 min); a lecture's length is set on its course. */
export const LAB_PERIODS = 2
export const TUTORIAL_PERIODS = 1
export const DEFAULT_LECTURE_PERIODS = 2
export const periodsFor = (type: SessionType, lecturePeriods: number | undefined) =>
  type === 'Lab' ? LAB_PERIODS : type === 'Tutorial' ? TUTORIAL_PERIODS : lecturePeriods ?? DEFAULT_LECTURE_PERIODS
export const minutesFor = (periods: number) => periods * 50
export const durationLabel = (periods: number) => `${minutesFor(periods)} min · ${periods} period${periods === 1 ? '' : 's'}`

export const periodRange = (start: number, count: number) =>
  count <= 1 ? `P${start}` : `P${start}–P${start + count - 1}`

// ---------------------------------------------------------------- importing an existing timetable
// Mirrors Features/TimetableImport/TimetableImportContracts.cs.

export type ImportIssueKind =
  | 'AmbiguousStaff'
  | 'UnknownStaff'
  | 'UnknownRoom'
  | 'MissingRoom'
  | 'MissingCourseCode'
  | 'CourseNameDiffers'

export interface ImportTotals {
  classesRead: number
  sessions: number
  willImport: number
  /** Left out because something essential (room, course) is missing. */
  skipped: number
  /** Already on this term's timetable, so not added again. */
  alreadyOnTimetable: number
  withWarnings: number
  staffPending: number
  needsAttention: number
}

export interface PlannedCreation {
  recordType: string
  alreadyThere: number
  willBeAdded: number
  examples: string[]
}

export interface MatchSummary {
  recordType: string
  recognised: number
  notRecognised: number
  notRecognisedExamples: string[]
}

export interface ImportIssueOption {
  value: string
  label: string
}

/** One thing the system will not decide alone, covering every class it affects rather than one per row. */
export interface ImportIssue {
  id: string
  kind: ImportIssueKind
  title: string
  detail: string
  where: string[]
  affectedClasses: number
  /** True when the class cannot be stored at all until this is answered. */
  blocking: boolean
  suggestedValue: string | null
  whatHappensIfIgnored: string
  options: ImportIssueOption[]
}

export interface ImportConflict {
  code: string
  ruleId: string
  message: string
  where: string
}

export interface ImportSession {
  index: number
  courseCode: string | null
  courseName: string | null
  type: SessionType
  day: TeachingDay
  startPeriod: number
  periodCount: number
  roomCode: string | null
  staff: string[]
  groups: string[]
  staffPending: boolean
  willImport: boolean
  skipReason: string | null
  warnings: string[]
}

export interface ImportPreview {
  fileName: string
  termLabel: string
  totals: ImportTotals
  willCreate: PlannedCreation[]
  matched: MatchSummary[]
  needsAttention: ImportIssue[]
  conflicts: ImportConflict[]
  sessions: ImportSession[]
}

export interface ImportResolution {
  issueId: string
  choice: string | null
}

export interface ImportCommitResult {
  programsCreated: number
  specializationsCreated: number
  departmentsCreated: number
  groupsCreated: number
  coursesCreated: number
  offeringsCreated: number
  staffAssignmentsCreated: number
  sessionsCreated: number
  sessionsSkipped: number
  sessionsAlreadyPresent: number
  sessionsWithWarnings: number
}

// ─── Course & Audience workbook import ───────────────────────────────────────

export interface AudienceImportChoice { key: string; label: string }

export interface AudienceImportCourseRow {
  row: number
  code: string
  name: string | null
  /** New, Exists, Review (new but flagged in the template — held back), Error or Skipped. */
  status: 'New' | 'Exists' | 'Review' | 'Error' | 'Skipped'
  message: string | null
}

export interface AudienceImportAudienceRow {
  row: number
  courseCode: string
  asWritten: string
  /** WillAdd, AlreadyThere, NeedsChoice, Conflict, Error or Skipped. */
  status: 'WillAdd' | 'AlreadyThere' | 'NeedsChoice' | 'Conflict' | 'Error' | 'Skipped'
  resolved: string | null
  message: string | null
  choices: AudienceImportChoice[]
  suggested: AudienceImportChoice | null
  chosenKey: string | null
}

export interface AudienceImportTotals {
  coursesNew: number
  coursesExisting: number
  coursesWithProblems: number
  offeringsToCreate: number
  audiencesToAdd: number
  audiencesAlreadyThere: number
  needsChoice: number
  conflicts: number
  errors: number
  skipped: number
}

export interface AudienceImportPreview {
  fileName: string
  termLabel: string
  totals: AudienceImportTotals
  courses: AudienceImportCourseRow[]
  audiences: AudienceImportAudienceRow[]
  teachingPatternNote: string
}

/** `sheet` is "catalog" for a held-back catalogue row ("import"); otherwise the pick is for an audience row. */
export interface AudienceImportResolution { row: number; choice: string; sheet?: 'catalog' | 'audience' }

export interface AudienceImportCommitResult {
  coursesCreated: number
  offeringsCreated: number
  audiencesAdded: number
  audiencesAlreadyThere: number
  rowsNotImported: number
}

/** A person who can sign in. Accounts are created by an admin; there is no self-registration. */
export interface AppUser {
  id: number
  email: string
  displayName: string
  isActive: boolean
  isAdmin: boolean
  createdAtUtc: string
  lastLoginAtUtc: string | null
}


// ── Lecture Splitting ───────────────────────────────────────────────────────────────────────────────────────────

export type LectureSplitStatus = 'NotCreated' | 'Complete' | 'NeedsAttention'

/** A session's lecture (batch) as the timetable shows it: planned groups versus the groups that actually attend. */
export interface SessionLectureBatch {
  batchId: number
  planId: number
  position: number
  label: string | null
  displayLabel: string
  plannedGroupIds: number[]
  differsFromPlan: boolean
  addedGroupIds: number[]
  removedGroupIds: number[]
}

export interface LectureSplitSummaryBatch {
  id: number
  position: number
  label: string | null
  displayLabel: string
  groupIds: number[]
}

/** One saved plan, as the Timetable needs it for cards and notices. */
export interface LectureSplitSummary {
  planId: number
  offeringId: number
  programId: number
  level: number
  version: number
  status: LectureSplitStatus
  unassignedGroupIds: number[]
  ineligibleGroupIds: number[]
  batches: LectureSplitSummaryBatch[]
}

export interface SplitGroup {
  id: number
  name: string
  displayName: string
  sectionId: number | null
  sectionName: string | null
  specializationId: number | null
  specializationName: string | null
  studentCount: number | null
  isArchived: boolean
  isEligible: boolean
}

export interface SplitSession {
  sessionId: number
  batchId: number | null
  day: TeachingDay
  startPeriod: number
  periodCount: number
  isOnline: boolean
  roomCode: string | null
  groupIds: number[]
  addedGroupIds: number[]
  removedGroupIds: number[]
  differsFromPlan: boolean
}

export interface SplitBatch {
  id: number
  position: number
  label: string | null
  displayLabel: string
  groupIds: number[]
  sessions: SplitSession[]
}

export type SessionFit = 'Groupless' | 'ExactMatch' | 'SubsetOfOneBatch' | 'CrossesBatches' | 'HasGroupsOutsidePlan'

export interface UnlinkedSession {
  session: SplitSession
  fit: SessionFit
  batchId: number | null
  batchIndex: number | null
  canBeLinked: boolean
}

export interface LectureSplitPlan {
  termId: number
  offeringId: number
  courseCode: string
  courseName: string
  programId: number
  programName: string
  level: number
  planId: number | null
  version: number
  status: LectureSplitStatus
  unassignedGroupIds: number[]
  ineligibleGroupIds: number[]
  groups: SplitGroup[]
  batches: SplitBatch[]
  unlinkedSessions: UnlinkedSession[]
}

export interface BatchInput {
  id: number | null
  label: string | null
  groupIds: number[]
}

export interface SplitIssue {
  code: string
  message: string
  batchIndex: number | null
  groupId: number | null
}

export type BatchChange = 'Unchanged' | 'Changed' | 'Removed' | 'Added'
export type SessionImpactKind = 'Unaffected' | 'NowMatchesPlan' | 'NowDiffersFromPlan' | 'BatchRemoved'

export interface GroupDrift {
  added: number[]
  removed: number[]
}

export interface BatchImpact {
  batchId: number | null
  newIndex: number | null
  change: BatchChange
  groupsAdded: number[]
  groupsRemoved: number[]
}

export interface SessionImpact {
  session: SplitSession
  batchId: number
  batchLabel: string
  kind: SessionImpactKind
  driftBefore: GroupDrift
  driftAfter: GroupDrift | null
}

export interface LectureSplitPreview {
  isValid: boolean
  issues: SplitIssue[]
  currentVersion: number
  batches: BatchImpact[]
  sessions: SessionImpact[]
  unlinkedSessions: UnlinkedSession[]
  sessionsNeedingDecision: number[]
  requiresAcknowledgement: boolean
  impactHash: string
}

export type RemovalAction = 'Detach' | 'Delete'

export interface SaveLectureSplitRequest {
  expectedVersion: number
  acknowledgedImpactHash: string | null
  batches: BatchInput[]
  resolutions?: { sessionId: number; action: RemovalAction }[]
  linkSessions?: { sessionId: number; batchIndex: number }[]
}

/** The `details` of a refused lecture split request. */
export interface LectureSplitProblem {
  code: string
  issues: SplitIssue[]
  currentImpactHash: string | null
  currentVersion: number | null
}

// ── Excel Timetable Import ───────────────────────────────────────────────────

export interface ExcelSheetInfo {
  name: string
  rowCount: number
  columnCount: number
  mergedCellCount: number
}

export interface ExcelInspectResult {
  fileName: string
  termLabel: string
  termHasExistingSessions: boolean
  existingSessionCount: number
  sheets: ExcelSheetInfo[]
  suggestedCoursesSheet: string | null
  suggestedStaffSheet: string | null
}

export interface NewRoomDraft {
  code: string
  type: RoomType
}

export interface NewStaffDraft {
  fullName: string
  role: StaffRole
  email?: string | null
  employmentType: EmploymentType
}

export interface NewCourseDraft {
  code: string
  name: string
  lecturePeriods: number
  components: SessionType[]
}

export interface NewGroupDraft {
  name: string
  programId: number | null
  level: number | null
  studentCount?: number | null
  sectionId?: number | null
}

export interface GroupScopeChoice {
  programId: number
  level: number
  sectionId: number | null
}

export interface ExcelGroupScopeOption {
  programId: number
  level: number
  sectionId: number | null
  label: string
}

export interface ExcelPlannedGroup {
  key: string
  name: string
  programId: number
  programName: string
  level: number
  sectionId: number | null
  departmentName: string | null
  courses: string[]
}

export type ExcelEntityKind = 'staff' | 'room' | 'course' | 'group'
export type ExcelEntityAction = 'link' | 'create' | 'tba' | 'skip' | 'scope'

export interface ExcelEntityResolution {
  kind: ExcelEntityKind
  key: string
  action: ExcelEntityAction
  existingId?: number | null
  newRoom?: NewRoomDraft | null
  newStaff?: NewStaffDraft | null
  newCourse?: NewCourseDraft | null
  newGroup?: NewGroupDraft | null
  groupScope?: GroupScopeChoice | null
  groupScopes?: GroupScopeChoice[] | null
}

export type ExcelDecisionKind = 'sessionType' | 'noGroup' | 'adjacentMerge' | 'linePair'

export interface ExcelCellDecision {
  kind: ExcelDecisionKind
  key: string
  choice: string
}

export interface ExcelImportResolutions {
  entities: ExcelEntityResolution[]
  decisions: ExcelCellDecision[]
}

export interface ExcelMatchCandidate {
  id: number
  label: string
  reason: string
  score: number
}

export interface ExcelEntityIssue {
  kind: ExcelEntityKind
  key: string
  rawText: string
  occurrences: number
  cellAddresses: string[]
  status: 'fuzzy' | 'unknown' | 'ambiguous' | 'shared'
  candidates: ExcelMatchCandidate[]
  resolved: boolean
  resolutionSummary: string | null
  requiresGroupScope?: boolean
  scopeOptions?: ExcelGroupScopeOption[] | null
  isSharedDefault?: boolean
  selectedScopes?: GroupScopeChoice[] | null
}

export interface ExcelChoiceOption {
  value: string
  label: string
}

export interface ExcelCellDecisionItem {
  kind: ExcelDecisionKind
  key: string
  title: string
  detail: string
  cellAddresses: string[]
  suggestedChoice: string | null
  options: ExcelChoiceOption[]
  resolved: boolean
  chosen: string | null
}

export interface ExcelMergeMismatch {
  cellAddress: string
  coursesMerge: string
  staffMerge: string
  detail: string
}

export interface ExcelSkippedCell {
  cellAddress: string
  roomCode: string
  rawCourse: string
  rawStaff: string
  reason: string
}

export interface ExcelPreviewSession {
  key: string
  cellAddress: string
  day: TeachingDay
  startPeriod: number
  periodCount: number
  isOnline: boolean
  roomLabel: string | null
  courseCode: string
  courseName: string
  type: SessionType | null
  groups: string[]
  staff: string[]
  staffTba: boolean
  wholeLevel: boolean
  willImport: boolean
  skipReason: string | null
  issues: SchedulingIssue[]
  audiences?: string[] | null
}

export interface ExcelPreviewTotals {
  cellsRead: number
  sessionsToCreate: number
  sessionsSkipped: number
  withConflicts: number
  withWarnings: number
  pendingEntityDecisions: number
  pendingCellDecisions: number
  mergeMismatches: number
  excludedRoomCells: number
  newRooms: number
  newStaff: number
  newCourses: number
  newGroups: number
}

export interface ExcelAutoMatchedItem {
  kind: ExcelEntityKind
  key: string
  rawText: string
  matchedLabel: string
  occurrences: number
}

export interface ExcelImportPreview {
  fileName: string
  termLabel: string
  coursesSheet: string
  staffSheet: string
  termHasExistingSessions: boolean
  existingSessionCount: number
  canCommit: boolean
  totals: ExcelPreviewTotals
  entityIssues: ExcelEntityIssue[]
  cellDecisions: ExcelCellDecisionItem[]
  mergeMismatches: ExcelMergeMismatch[]
  skippedCells: ExcelSkippedCell[]
  sessions: ExcelPreviewSession[]
  autoMatched?: ExcelAutoMatchedItem[]
  groupsToCreate?: ExcelPlannedGroup[]
  groupScopeOptions?: ExcelGroupScopeOption[]
}

export interface ExcelImportCommitResult {
  roomsCreated: number
  staffCreated: number
  coursesCreated: number
  groupsCreated: number
  offeringsCreated: number
  sessionsCreated: number
  sessionsSkipped: number
  warningsCount: number
}
