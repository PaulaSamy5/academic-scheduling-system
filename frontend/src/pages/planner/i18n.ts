import { useCallback, useEffect, useState } from 'react'
import type { TeachingDay } from '../../api/types'

export type Lang = 'ar' | 'en'

const KEY = 'planner.lang'

/** The language of the planner chat: Egyptian Arabic or English. Remembered in this browser; Arabic by default. */
export function useLang(): [Lang, (l: Lang) => void] {
  const read = (): Lang => { try { return localStorage.getItem(KEY) === 'en' ? 'en' : 'ar' } catch { return 'ar' } }
  const [lang, setLang] = useState<Lang>(read)
  useEffect(() => { try { localStorage.setItem(KEY, lang) } catch { /* not remembered */ } }, [lang])
  return [lang, useCallback((l: Lang) => setLang(l), [])]
}

const DAYS: Record<Lang, Record<TeachingDay, string>> = {
  ar: { Saturday: 'السبت', Sunday: 'الأحد', Monday: 'الاثنين', Tuesday: 'الثلاثاء', Wednesday: 'الأربعاء', Thursday: 'الخميس' },
  en: { Saturday: 'Saturday', Sunday: 'Sunday', Monday: 'Monday', Tuesday: 'Tuesday', Wednesday: 'Wednesday', Thursday: 'Thursday' },
}

export const dayName = (lang: Lang, d: TeachingDay): string => DAYS[lang][d]
export const daysList = (lang: Lang, days: readonly TeachingDay[]): string => days.map((d) => dayName(lang, d)).join(lang === 'ar' ? '، ' : ', ')

const TYPES: Record<Lang, Record<string, string>> = {
  ar: { Lecture: 'محاضرة', Tutorial: 'سكشن', Lab: 'معمل' },
  en: { Lecture: 'Lecture', Tutorial: 'Section', Lab: 'Lab' },
}

export const typeName = (lang: Lang, type: string): string => TYPES[lang][type] ?? type

const AR_LEVEL = ['', 'أولى', 'تانية', 'تالتة', 'رابعة']
export const levelName = (lang: Lang, level: number): string =>
  level === 0
    ? (lang === 'ar' ? 'جدد (Newcomers)' : 'Newcomers')
    : (lang === 'ar' ? `سنة ${AR_LEVEL[level] ?? level}` : `Level ${level}`)

export interface Strings {
  title: string
  subtitle: string
  welcomeTitle: string
  welcomeBody: string[]
  generate: string
  generating: string
  generatingHint: string
  scope: string
  programs: string
  allPrograms: string
  levels: string
  allLevels: string
  term: string
  newTimetable: string
  chatTitle: string
  placeholder: string
  send: string
  thinking: string
  tryAsking: string
  examples: string[]
  yourRequests: string
  noRequests: string
  removeRequest: string
  undo: string
  you: string
  agent: string
  changed: (n: number) => string
  showChanges: string
  hideChanges: string
  more: (n: number) => string
  newSession: string
  board: string
  byGroup: string
  byTeacher: string
  program: string
  level: string
  group: string
  allGroups: string
  teacher: string
  allTeachers: string
  weekOf: (name: string) => string
  studyDays: string
  weeklyHoliday: string
  extraHoliday: string
  freeDays: string
  noFreeDays: string
  holiday: string
  extra: string
  freeDay: string
  period: string
  dragHint: string
  teacherTba: string
  wholeLevel: string
  online: string
  edited: string
  editedCount: (n: number) => string
  details: string
  day: string
  startsAt: string
  room: string
  chooseRoom: string
  suggested: string
  putBack: string
  nothingSelected: string
  noIssues: string
  checking: string
  valid: string
  conflicts: (n: number) => string
  warnings: (n: number) => string
  notChecked: string
  planNotes: string
  unplaced: (n: number) => string
  review: string
  saveDraft: string
  savedDraft: string
  openDraft: string
  noDrafts: string
  discard: string
  discardTitle: string
  discardBody: string
  keep: string
  cancel: string
  apply: string
  applying: string
  applyTitle: string
  applySubtitle: string
  willCreate: (n: number) => string
  willMove: (n: number) => string
  nothingChanges: string
  understood: string
  checkedOk: string
  cannotApply: (n: number) => string
  after: string
  draftName: string
  save: string
  saving: string
  applied: (created: number, moved: number) => string
  errorGeneric: string
  language: string
}

const ar: Strings = {
  title: 'مساعد الجدول الدراسي',
  subtitle: 'بيجهز جدول مقترح وانت تعدّل عليه بالكلام. مفيش حاجة بتتغير في الجدول الرسمي غير لما توافق وتطبّق.',
  welcomeTitle: 'أهلاً بيك!',
  welcomeBody: [
    'أنا مساعد إعداد الجدول الدراسي.',
    'هراجع مواعيد الدكاترة والمعيدين والمجموعات، وهجهزلك جدول مبدئي بناءً على قواعد الكلية.',
    'كل دفعة هيكون ليها خمسة أيام دراسة، والسبت أو الخميس إجازة، وسنة رابعة ليها يوم إجازة إضافي.',
    'بعد ما أجهز الجدول تقدر تطلب مني أي تعديل هنا في الشات.',
  ],
  generate: 'جهّز الجدول المبدئي',
  generating: 'بجهّز الجدول…',
  generatingHint: 'بيراجع كل المواعيد والقاعات والتعارضات، وممكن ياخد لحد نص دقيقة.',
  scope: 'هجهّز جدول لـ',
  programs: 'البرنامج',
  allPrograms: 'كل البرامج',
  levels: 'السنة',
  allLevels: 'كل السنين',
  term: 'الترم',
  newTimetable: 'جدول جديد',
  chatTitle: 'الشات',
  placeholder: 'اكتب اللي عايزه… مثلاً: خلي دكتور أحمد أجازته يوم الاتنين',
  send: 'ابعت',
  thinking: 'بفكر…',
  tryAsking: 'جرّب تقول',
  examples: ['سنة رابعة أجازتها التلات', 'قلل الفترات الفاضية بين المحاضرات', 'حاول تفضّي يوم السبت للمعيدين', 'خلي يوم الخميس أجازة لأكبر عدد من المجموعات'],
  yourRequests: 'طلباتك',
  noRequests: 'لسه مطلبتش حاجة',
  removeRequest: 'شيل الطلب ده',
  undo: 'رجّع آخر تعديل',
  you: 'انت',
  agent: 'المساعد',
  changed: (n) => (n === 1 ? 'اتغيّرت جلسة واحدة' : n === 2 ? 'اتغيّرت جلستين' : n <= 10 ? `اتغيّرت ${n} جلسات` : `اتغيّرت ${n} جلسة`),
  showChanges: 'اعرض اللي اتغيّر',
  hideChanges: 'اخفي',
  more: (n) => `وكمان ${n}`,
  newSession: 'جديدة',
  board: 'الجدول المقترح',
  byGroup: 'مجموعة',
  byTeacher: 'دكتور/معيد',
  program: 'البرنامج',
  level: 'السنة',
  group: 'المجموعة',
  allGroups: 'كل المجموعات',
  teacher: 'الدكتور/المعيد',
  allTeachers: 'كل الدكاترة والمعيدين',
  weekOf: (name) => `أسبوع ${name}`,
  studyDays: 'أيام الدراسة',
  weeklyHoliday: 'الإجازة الأسبوعية',
  extraHoliday: 'إجازة إضافية',
  freeDays: 'الأيام الفاضية',
  noFreeDays: 'مفيش أيام فاضية',
  holiday: 'إجازة',
  extra: 'إجازة إضافية',
  freeDay: 'يوم فاضي',
  period: 'الفترة',
  dragHint: 'اسحب أي جلسة ليوم وفترة تانيين، أو اختارها وعدّل من اللوحة.',
  teacherTba: 'المدرّس لسه محدّش',
  wholeLevel: 'السنة كلها',
  online: 'أونلاين',
  edited: 'معدّلة',
  editedCount: (n) => (n === 1 ? 'جلسة معدّلة بإيدك' : n === 2 ? 'جلستين معدّلين بإيدك' : `${n} جلسة معدّلة بإيدك`),
  details: 'تفاصيل الجلسة',
  day: 'اليوم',
  startsAt: 'بتبدأ في الفترة',
  room: 'القاعة',
  chooseRoom: 'اختار قاعة',
  suggested: 'المقترح',
  putBack: 'رجّعها',
  nothingSelected: 'اختار أي جلسة عشان تشوف تفاصيلها، تحرّكها، أو تعرف فيها تعارض إيه.',
  noIssues: 'مفيش تعارض ولا تحذير على الجلسة دي.',
  checking: 'بتأكد…',
  valid: 'سليم',
  conflicts: (n) => (n === 1 ? 'تعارض واحد' : n === 2 ? 'تعارضين' : `${n} تعارضات`),
  warnings: (n) => (n === 0 ? 'من غير تحذيرات' : n === 1 ? 'تحذير واحد' : n === 2 ? 'تحذيرين' : `${n} تحذيرات`),
  notChecked: 'لسه متراجعش',
  planNotes: 'ملاحظات على الجدول',
  unplaced: (n) => `${n} جلسة من غير ميعاد`,
  review: 'راجع وطبّق',
  saveDraft: 'احفظ المسودة',
  savedDraft: 'المسودة اتحفظت. الجدول الرسمي ما اتغيّرش.',
  openDraft: 'افتح مسودة محفوظة',
  noDrafts: 'مفيش مسودات محفوظة',
  discard: 'ابدأ من جديد',
  discardTitle: 'تبدأ من جديد؟',
  discardBody: 'الجدول المقترح والتعديلات اللي عملتها هيتمسحوا. الجدول الرسمي مش هيتأثر.',
  keep: 'خليني كمّل',
  cancel: 'إلغاء',
  apply: 'طبّق على الجدول الرسمي',
  applying: 'بطبّق…',
  applyTitle: 'تطبيق على الجدول الرسمي',
  applySubtitle: 'ده الخطوة الوحيدة اللي بتغيّر الجدول الرسمي.',
  willCreate: (n) => (n === 1 ? 'هتتضاف جلسة جديدة' : n === 2 ? 'هتتضاف جلستين جداد' : `هتتضاف ${n} جلسة جديدة`),
  willMove: (n) => (n === 1 ? 'هتتحرك جلسة موجودة' : n === 2 ? 'هتتحرك جلستين موجودين' : `هتتحرك ${n} جلسة موجودة`),
  nothingChanges: 'مفيش حاجة هتتغير: الجدول المقترح زي الرسمي.',
  understood: 'فاهم إن ده بيغيّر الجدول الرسمي.',
  checkedOk: 'السيرفر راجع الجدول كله: مفيش تعارض.',
  cannotApply: (n) => `مينفعش أطبّق لسه: فيه ${n} مشكلة. صلّحها من الجدول وجرّب تاني. مفيش حاجة اتغيّرت.`,
  after: 'بعد التطبيق راجعه في صفحة الجدول.',
  draftName: 'اسم المسودة',
  save: 'احفظ',
  saving: 'بحفظ…',
  applied: (c, m) => `اتطبّق على الجدول الرسمي: ${c} جديدة و${m} اتحركت.`,
  errorGeneric: 'حصلت مشكلة. جرّب تاني.',
  language: 'اللغة',
}

const en: Strings = {
  title: 'Timetable assistant',
  subtitle: 'It prepares a proposed timetable and you adjust it by chatting. The official timetable does not change until you approve and apply.',
  welcomeTitle: 'Welcome!',
  welcomeBody: [
    'I am the timetable assistant.',
    'I will review the doctors, teaching assistants and groups, and prepare a first timetable from the college rules.',
    'Every group studies five days a week: Saturday or Thursday is off, and Level 4 has one more day off.',
    'Once it is ready you can ask me for any change here in the chat.',
  ],
  generate: 'Generate Initial Timetable',
  generating: 'Preparing the timetable…',
  generatingHint: 'It checks every time slot, room and clash, and can take up to half a minute.',
  scope: 'Prepare a timetable for',
  programs: 'Program',
  allPrograms: 'All programs',
  levels: 'Level',
  allLevels: 'All levels',
  term: 'Term',
  newTimetable: 'New timetable',
  chatTitle: 'Chat',
  placeholder: 'Type what you want… for example: make Dr Ahmed off on Monday',
  send: 'Send',
  thinking: 'Thinking…',
  tryAsking: 'Try saying',
  examples: ['Level 4 day off Tuesday', 'reduce the gaps between lectures', 'free Saturday for the TAs', 'Thursday off for as many groups as possible'],
  yourRequests: 'Your requests',
  noRequests: 'No requests yet',
  removeRequest: 'Remove this request',
  undo: 'Undo the last change',
  you: 'You',
  agent: 'Assistant',
  changed: (n) => `${n} session${n === 1 ? '' : 's'} changed`,
  showChanges: 'Show what changed',
  hideChanges: 'Hide',
  more: (n) => `and ${n} more`,
  newSession: 'new',
  board: 'Proposed timetable',
  byGroup: 'Group',
  byTeacher: 'Teacher',
  program: 'Program',
  level: 'Level',
  group: 'Group',
  allGroups: 'All groups',
  teacher: 'Teacher',
  allTeachers: 'All doctors and TAs',
  weekOf: (name) => `${name}'s week`,
  studyDays: 'Study days',
  weeklyHoliday: 'Weekly holiday',
  extraHoliday: 'Extra holiday',
  freeDays: 'Free days',
  noFreeDays: 'No free days',
  holiday: 'Day off',
  extra: 'Extra day off',
  freeDay: 'Free day',
  period: 'Period',
  dragHint: 'Drag a session to another day and period, or select it and use the panel.',
  teacherTba: 'Teacher TBA',
  wholeLevel: 'Whole level',
  online: 'Online',
  edited: 'edited',
  editedCount: (n) => `${n} session${n === 1 ? '' : 's'} edited by hand`,
  details: 'Session details',
  day: 'Day',
  startsAt: 'Starts at period',
  room: 'Room',
  chooseRoom: 'Choose a room',
  suggested: 'Suggested',
  putBack: 'Put it back',
  nothingSelected: 'Select a session to see its details, move it, or see what is wrong with it.',
  noIssues: 'No conflicts or warnings for this session.',
  checking: 'Checking…',
  valid: 'Valid',
  conflicts: (n) => `${n} conflict${n === 1 ? '' : 's'}`,
  warnings: (n) => (n === 0 ? 'no warnings' : `${n} warning${n === 1 ? '' : 's'}`),
  notChecked: 'Not checked yet',
  planNotes: 'Notes about the timetable',
  unplaced: (n) => `${n} session${n === 1 ? '' : 's'} without a time`,
  review: 'Review & apply',
  saveDraft: 'Save draft',
  savedDraft: 'Draft saved. The official timetable was not changed.',
  openDraft: 'Open a saved draft',
  noDrafts: 'No saved drafts',
  discard: 'Start over',
  discardTitle: 'Start over?',
  discardBody: 'The proposed timetable and your edits will be cleared. The official timetable is not affected.',
  keep: 'Keep working',
  cancel: 'Cancel',
  apply: 'Apply to the official timetable',
  applying: 'Applying…',
  applyTitle: 'Apply to the official timetable',
  applySubtitle: 'This is the only step that changes the official timetable.',
  willCreate: (n) => `${n} new session${n === 1 ? '' : 's'} will be created`,
  willMove: (n) => `${n} existing session${n === 1 ? '' : 's'} will move`,
  nothingChanges: 'Nothing will change: the proposed timetable matches the official one.',
  understood: 'I understand this changes the official timetable.',
  checkedOk: 'The server checked the whole timetable: no conflicts.',
  cannotApply: (n) => `It cannot be applied yet: ${n} problem(s) remain. Fix them on the board and try again. Nothing was changed.`,
  after: 'After applying, review it on the Timetable page.',
  draftName: 'Draft name',
  save: 'Save',
  saving: 'Saving…',
  applied: (c, m) => `Applied to the official timetable: ${c} created, ${m} moved.`,
  errorGeneric: 'Something went wrong. Try again.',
  language: 'Language',
}

export const STRINGS: Record<Lang, Strings> = { ar, en }
