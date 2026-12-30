import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from './client'
import { useToast } from '../components/toast'
import type {
  AcademicYear,
  Course,
  CourseYearStaff,
  Group,
  LectureSplitPlan,
  LectureSplitPreview,
  LectureSplitSummary,
  Offering,
  PlacementCheck,
  Program,
  Room,
  Section,
  Session,
  SessionDraft,
  AudienceImportCommitResult,
  AudienceImportPreview,
  AudienceImportResolution,
  ImportCommitResult,
  ImportPreview,
  ImportResolution,
  ExcelInspectResult,
  ExcelImportPreview,
  ExcelImportCommitResult,
  ExcelImportResolutions,
  ReusePreview,
  SaveLectureSplitRequest,
  BatchInput,
  SlotAvailability,
  Staff,
  Timetable,
} from './types'

export const keys = {
  years: ['years'] as const,
  programs: ['programs'] as const,
  courses: ['courses'] as const,
  rooms: ['rooms'] as const,
  staff: ['staff'] as const,
  sections: (yearId: number) => ['sections', yearId] as const,
  groups: (yearId: number) => ['groups', yearId] as const,
  offerings: (termId: number) => ['offerings', termId] as const,
  timetable: (termId: number) => ['timetable', termId] as const,
  lectureSplits: (termId: number) => ['lecture-splits', termId] as const,
  lectureSplit: (termId: number, offeringId: number, programId: number, level: number) => ['lecture-split', termId, offeringId, programId, level] as const,
  yearStaff: (yearId: number) => ['year-staff', yearId] as const,
}

export const useYears = () => useQuery({ queryKey: keys.years, queryFn: () => api.get<AcademicYear[]>('/api/academic-years') })
export const usePrograms = () => useQuery({ queryKey: keys.programs, queryFn: () => api.get<Program[]>('/api/programs') })
export const useCourses = () => useQuery({ queryKey: keys.courses, queryFn: () => api.get<Course[]>('/api/courses') })
export const useRooms = () => useQuery({ queryKey: keys.rooms, queryFn: () => api.get<Room[]>('/api/rooms') })
export const useStaff = () => useQuery({ queryKey: keys.staff, queryFn: () => api.get<Staff[]>('/api/staff') })

/** Every course's yearly staff (R-STF-18) for one academic year, as defaults for that year's offerings. */
export const useYearStaff = (yearId: number | undefined) =>
  useQuery({
    queryKey: keys.yearStaff(yearId ?? 0),
    queryFn: () => api.get<CourseYearStaff[]>(`/api/academic-years/${yearId}/course-staff`),
    enabled: !!yearId,
  })

/**
 * What reusing an earlier term's staff would add to a term's offerings. Reading it changes nothing; `courseId` narrows it to one course.
 * It is fetched fresh each time, because it is only a preview of the data as it is now.
 */
export const useStaffReusePreview = (termId: number | undefined, sourceTermId: number | undefined, courseId?: number) =>
  useQuery({
    queryKey: ['staff-reuse', termId ?? 0, sourceTermId ?? 0, courseId ?? 0],
    queryFn: () => api.get<ReusePreview>(`/api/terms/${termId}/staff-reuse/preview?sourceTermId=${sourceTermId}${courseId ? `&courseId=${courseId}` : ''}`),
    enabled: !!termId && !!sourceTermId,
    staleTime: 0,
    gcTime: 0,
  })

export const useSections = (yearId: number | undefined, termId?: number) =>
  useQuery({
    queryKey: [...keys.sections(yearId ?? 0), termId ?? 'all'] as const,
    queryFn: () => api.get<Section[]>(`/api/academic-years/${yearId}/sections${termId ? `?termId=${termId}` : ''}`),
    enabled: !!yearId,
  })

export const useGroups = (yearId: number | undefined, termId?: number) =>
  useQuery({
    queryKey: [...keys.groups(yearId ?? 0), termId ?? 'all'] as const,
    queryFn: () => api.get<Group[]>(`/api/academic-years/${yearId}/groups${termId ? `?termId=${termId}` : ''}`),
    enabled: !!yearId,
  })

export const useOfferings = (termId: number | undefined) =>
  useQuery({
    queryKey: keys.offerings(termId ?? 0),
    queryFn: () => api.get<Offering[]>(`/api/terms/${termId}/offerings`),
    enabled: !!termId,
  })

export const useTimetable = (termId: number | undefined) =>
  useQuery({
    queryKey: keys.timetable(termId ?? 0),
    queryFn: () => api.get<Timetable>(`/api/terms/${termId}/timetable`),
    enabled: !!termId,
  })

/** Every saved lecture split plan of the term (Lecture Splitting): the To Schedule cards and Needs Attention notices come from it. */
export const useLectureSplits = (termId: number | undefined) =>
  useQuery({
    queryKey: keys.lectureSplits(termId ?? 0),
    queryFn: () => api.get<LectureSplitSummary[]>(`/api/terms/${termId}/lecture-splits`),
    enabled: !!termId,
  })

const splitUrl = (termId: number, offeringId: number) => `/api/terms/${termId}/offerings/${offeringId}/lecture-split`
const splitQuery = (programId: number, level: number) => `?programId=${programId}&level=${level}`

/** Lecture Splitting API: read, preview (saves nothing), save, remove, and the explicit session link. See docs/LECTURE-SPLITTING.md. */
export const lectureSplitApi = {
  get: (termId: number, offeringId: number, programId: number, level: number) =>
    api.get<LectureSplitPlan>(splitUrl(termId, offeringId) + splitQuery(programId, level)),
  preview: (termId: number, offeringId: number, programId: number, level: number, batches: BatchInput[]) =>
    api.post<LectureSplitPreview>(splitUrl(termId, offeringId) + '/preview' + splitQuery(programId, level), { batches }),
  save: (termId: number, offeringId: number, programId: number, level: number, request: SaveLectureSplitRequest) =>
    api.put<LectureSplitPlan>(splitUrl(termId, offeringId) + splitQuery(programId, level), request),
  removePreview: (termId: number, offeringId: number, programId: number, level: number) =>
    api.post<LectureSplitPreview>(splitUrl(termId, offeringId) + '/remove-preview' + splitQuery(programId, level)),
  remove: (termId: number, offeringId: number, programId: number, level: number, request: Pick<SaveLectureSplitRequest, 'expectedVersion' | 'acknowledgedImpactHash' | 'resolutions'>) =>
    api.post<void>(splitUrl(termId, offeringId) + '/remove' + splitQuery(programId, level), request),
  setSessionBatch: (sessionId: number, lectureBatchId: number | null) =>
    api.put<void>(`/api/sessions/${sessionId}/lecture-batch`, { lectureBatchId }),
}

/** A mutation that refreshes the given queries when it succeeds.
 *  `onAfterInvalidate` is called after all invalidations resolve — use it to
 *  update local UI state (e.g. close a modal) without needing a separate
 *  `invalidateQueries` call that would race against in-flight refetches.
 *
 *  With `refreshInBackground` the mutation is finished (and `onAfterInvalidate` runs) as soon as the server has answered; the
 *  invalidated queries still refetch, but the person is not kept waiting for lists they are not looking at. Use it only when the
 *  follow-up needs nothing but the response, such as a confirmation built from what the server returned.
 *
 *  `successMessage` fires a green toast once the mutation (and its invalidation, unless backgrounded) has finished — a string,
 *  or a function of the result/input when the message needs to name what was saved. Omit it for actions that already give
 *  their own feedback (e.g. closing a dialog that shows the new state) or that are too frequent/minor to announce. */
export function useApiMutation<TInput, TResult = unknown>(
  fn: (input: TInput) => Promise<TResult>,
  invalidate: readonly (readonly unknown[])[],
  onAfterInvalidate?: (result: TResult, input: TInput) => void,
  options?: { refreshInBackground?: boolean; successMessage?: string | ((result: TResult, input: TInput) => string) },
) {
  const client = useQueryClient()
  const toast = useToast()
  return useMutation({
    mutationFn: fn,
    onSuccess: async (result, input) => {
      const refreshed = Promise.all(invalidate.map((queryKey) => client.invalidateQueries({ queryKey })))
      if (options?.refreshInBackground) {
        refreshed.catch(() => undefined)   // a failed refresh must not turn a saved change into an error
      } else {
        await refreshed
      }

      onAfterInvalidate?.(result, input)
      if (options?.successMessage) {
        toast.success(typeof options.successMessage === 'function' ? options.successMessage(result, input) : options.successMessage)
      }
    },
  })
}

/**
 * Importing a timetable that already exists on paper. The file is sent again with the commit rather than
 * being held on the server, so an abandoned review leaves nothing behind.
 */
export const timetableImportApi = {
  preview: (termId: number, file: File, resolutions: ImportResolution[]) =>
    api.postForm<ImportPreview>(`/api/terms/${termId}/timetable-import/preview`, file, {
      resolutions: JSON.stringify(resolutions),
    }),
  commit: (termId: number, file: File, resolutions: ImportResolution[]) =>
    api.postForm<ImportCommitResult>(`/api/terms/${termId}/timetable-import/commit`, file, {
      resolutions: JSON.stringify(resolutions),
    }),
}

/** Excel timetable import (2 sheets: courses + staff, merged cells = duration). */
export const excelTimetableImportApi = {
  inspect: (termId: number, file: File) =>
    api.postForm<ExcelInspectResult>(`/api/terms/${termId}/excel-timetable-import/inspect`, file),
  preview: (termId: number, file: File, coursesSheet: string, staffSheet: string, resolutions: ExcelImportResolutions) =>
    api.postForm<ExcelImportPreview>(`/api/terms/${termId}/excel-timetable-import/preview`, file, {
      coursesSheet,
      staffSheet,
      resolutions: JSON.stringify(resolutions),
    }),
  commit: (termId: number, file: File, coursesSheet: string, staffSheet: string, resolutions: ExcelImportResolutions) =>
    api.postForm<ExcelImportCommitResult>(`/api/terms/${termId}/excel-timetable-import/commit`, file, {
      coursesSheet,
      staffSheet,
      resolutions: JSON.stringify(resolutions),
    }),
}

/** The Course & Audience workbook import. As with the timetable import, the file is sent again with the commit. */
export const audienceImportApi = {
  preview: (termId: number, file: File, resolutions: AudienceImportResolution[]) =>
    api.postForm<AudienceImportPreview>(`/api/terms/${termId}/audience-import/preview`, file, {
      resolutions: JSON.stringify(resolutions),
    }),
  commit: (termId: number, file: File, resolutions: AudienceImportResolution[]) =>
    api.postForm<AudienceImportCommitResult>(`/api/terms/${termId}/audience-import/commit`, file, {
      resolutions: JSON.stringify(resolutions),
    }),
  downloadTemplate: () => api.downloadBlob('/api/audience-import/template', 'Course_Audience_Import_Template.xlsx'),
}

export const schedulingApi = {
  check: (termId: number, draft: SessionDraft, sessionId?: number) =>
    api.post<PlacementCheck>(`/api/terms/${termId}/sessions/check`, { sessionId: sessionId ?? null, draft }),
  week: (termId: number, draft: SessionDraft, sessionId?: number) =>
    api.post<SlotAvailability[]>(`/api/terms/${termId}/sessions/week`, { sessionId: sessionId ?? null, draft }),
  create: (termId: number, draft: SessionDraft) => api.post<Session>(`/api/terms/${termId}/sessions`, draft),
  update: (sessionId: number, draft: SessionDraft) => api.put<Session>(`/api/sessions/${sessionId}`, draft),
  remove: (sessionId: number) => api.del(`/api/sessions/${sessionId}`),
  clearTimetable: (termId: number) => api.del(`/api/terms/${termId}/sessions`),
}

/** Offerings API — for managing staff assigned to a course offering. */
export const offeringsApi = {
  /** Add a staff member to an offering's teaching list (R-STF-08). Needed before they can be assigned to sessions. */
  addStaff: (offeringId: number, staffId: number) =>
    api.post<Offering>(`/api/offerings/${offeringId}/staff`, { staffId }),
}
