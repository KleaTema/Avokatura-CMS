import { keepPreviousData, useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { api, unwrap } from '../../api/client'
import type { components } from '../../api/schema'
import type { PageRequest } from '../cases/api'
import { referenceKeys } from '../reference/api'

export type AdminUser = components['schemas']['UserResponse']
export type AdminRole = components['schemas']['RoleResponse']
export type CreateUserRequest = components['schemas']['CreateUserRequest']
export type UpdateUserRequest = components['schemas']['UpdateUserRequest']

/** '' | 'true' | 'false' as the URL holds it → the API's active filter. */
const activeParam = (value: string) => (value === '' ? undefined : value === 'true')

/** Filters of the users page: role code, office / institution public id, '' | 'true' | 'false'. */
export interface UserFilters {
  q: string
  role: string
  officeId: string
  institutionId: string
  active: string
  /** task 053m: the other columns ('' = none; dates yyyy-MM-dd) */
  position?: string
  lastLoginFrom?: string
  lastLoginTo?: string
  /** task 053n (the admin dashboard's cards): '' | 'true' | 'false'; created days; LINKED | NONE | BLOCKED; one user */
  noRole?: string
  neverLoggedIn?: string
  createdFrom?: string
  createdTo?: string
  login?: string
  userId?: string
}

/** Filters of the institutions page: type code, '' | 'true' | 'false', the parent's public id. */
export interface InstitutionFilters {
  q: string
  type: string
  active: string
  parentId: string
  /** task 053n: one institution (a dashboard row "what changed"), inactive included */
  institutionId?: string
}

/** Filters of the judges list: '' | 'true' | 'false', a court id. */
export interface JudgeFilters {
  q: string
  active: string
  courtId: string
}

export const adminKeys = {
  users: ['admin-users'] as const,
  userList: (f: UserFilters, p: PageRequest) => ['admin-users', 'list', f, p.cursor ?? null, p.size] as const,
  roles: ['admin-roles'] as const,
  offices: ['admin-offices'] as const,
  institutions: ['admin-institutions'] as const,
  institutionList: (f: InstitutionFilters, p: PageRequest) =>
    ['admin-institutions', 'list', f, p.cursor ?? null, p.size] as const,
  institutionSearch: (q: string) => ['institution-search', q] as const,
  // under 'institution-search': every institution change refreshes it (invalidateInstitutions)
  activeInstitutions: ['institution-search', 'active-list'] as const,
  // under 'admin-users': any user change (role, status, office) can change who may be head
  headCandidates: (officeId: string) => ['admin-users', 'head-candidates', officeId] as const,
  lookup: (list: string) => ['admin-lookups', list] as const,
  judgeList: (f: JudgeFilters, p: PageRequest) => ['admin-lookups', 'judges', f, p.cursor ?? null, p.size] as const,
}

/** One page of the users list, with the total. */
export const useAdminUsers = (f: UserFilters, p: PageRequest) =>
  useQuery({
    queryKey: adminKeys.userList(f, p),
    placeholderData: keepPreviousData,
    // live search: a newer text aborts this request
    queryFn: ({ signal }) =>
      api
        .GET('/api/identity/admin/users', {
          signal,
          params: {
            query: {
              q: f.q || undefined,
              role: f.role || undefined,
              officeId: f.officeId || undefined,
              institutionId: f.institutionId || undefined,
              active: activeParam(f.active),
              position: f.position || undefined,
              lastLoginFrom: f.lastLoginFrom || undefined,
              lastLoginTo: f.lastLoginTo || undefined,
              noRole: activeParam(f.noRole ?? ''),
              neverLoggedIn: activeParam(f.neverLoggedIn ?? ''),
              createdFrom: f.createdFrom || undefined,
              createdTo: f.createdTo || undefined,
              login: f.login || undefined,
              userId: f.userId || undefined,
              after: p.cursor,
              limit: p.size,
            },
          },
        })
        .then(unwrap),
  })

export const useAdminRoles = () =>
  useQuery({
    queryKey: adminKeys.roles,
    staleTime: Infinity,
    queryFn: () => api.GET('/api/identity/admin/roles').then(unwrap),
  })

export const useAdminOffices = (enabled = true) =>
  useQuery({
    queryKey: adminKeys.offices,
    enabled,
    staleTime: 5 * 60_000,
    queryFn: () => api.GET('/api/identity/admin/offices').then(unwrap),
  })

/** Type-ahead over active institutions (public names only); live search from 2 characters, the older request aborted. */
/**
 * Every active institution, by name (task 054a): loaded once and cached (no refetch while the app is open); an admin
 * change of institutions invalidates it. The pickers filter it in the browser.
 */
export const useActiveInstitutions = () =>
  useQuery({
    queryKey: adminKeys.activeInstitutions,
    staleTime: Infinity,
    queryFn: ({ signal }) => api.GET('/api/identity/institutions/active', { signal }).then(unwrap),
  })

export const useInstitutionSearch = (q: string, enabled = true) =>
  useQuery({
    queryKey: adminKeys.institutionSearch(q),
    enabled: enabled && q !== '',
    staleTime: 60_000,
    placeholderData: keepPreviousData,
    queryFn: ({ signal }) => api.GET('/api/identity/institutions', { params: { query: { q } }, signal }).then(unwrap),
  })

// A user change shows in the user lists and in the active-user counts of offices and institutions.
const invalidateUsers = (qc: QueryClient) =>
  Promise.all([
    qc.invalidateQueries({ queryKey: adminKeys.users }),
    qc.invalidateQueries({ queryKey: adminKeys.offices }),
    qc.invalidateQueries({ queryKey: adminKeys.institutions }),
  ])

export const useCreateUser = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: CreateUserRequest) => api.POST('/api/identity/admin/users', { body }).then(unwrap),
    onSuccess: () => invalidateUsers(qc),
  })
}

/** Change request 10.12.2026: edit a user — name, e-mail, and the office of an office user (audited ADMIN_CHANGE). */
export const useUpdateUser = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, body }: { id: string; body: UpdateUserRequest }) =>
      api.PUT('/api/identity/admin/users/{id}', { params: { path: { id } }, body }).then(unwrap),
    onSuccess: () => invalidateUsers(qc),
  })
}

export const useGrantRole = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, role }: { id: string; role: string }) =>
      api.POST('/api/identity/admin/users/{id}/roles', { params: { path: { id } }, body: { role } }).then(unwrap),
    onSuccess: () => invalidateUsers(qc),
  })
}

export const useRevokeRole = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, role }: { id: string; role: string }) =>
      api.DELETE('/api/identity/admin/users/{id}/roles/{role}', { params: { path: { id, role } } }).then(unwrap),
    onSuccess: () => invalidateUsers(qc),
  })
}

// ---------------------------------------------------------------- sign-in identities (task 051)

export type UserIdentity = components['schemas']['UserIdentityView']

export const useUserIdentities = (id: string) =>
  useQuery({
    queryKey: ['admin', 'users', id, 'identities'],
    queryFn: () => api.GET('/api/identity/admin/users/{id}/identities', { params: { path: { id } } }).then(unwrap),
  })

export const useUnlinkIdentity = () => {
  const qc = useQueryClient()
  return useMutation({
    // 204 has no body: success is the status
    mutationFn: async ({ id, identityId }: { id: string; identityId: string }) => {
      const result = await api.DELETE('/api/identity/admin/users/{id}/identities/{identityId}', {
        params: { path: { id, identityId } },
      })
      if (!result.response.ok) unwrap(result)
    },
    onSuccess: (_, { id }) => qc.invalidateQueries({ queryKey: ['admin', 'users', id, 'identities'] }),
  })
}

/** "Lejo sërish": lift the block of a sign-in account, with a reason (task 051). */
export const useAllowIdentity = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async ({ id, identityId, reason }: { id: string; identityId: string; reason: string }) => {
      const result = await api.POST('/api/identity/admin/users/{id}/identities/{identityId}/allow', {
        params: { path: { id, identityId } },
        body: { reason },
      })
      if (!result.response.ok) unwrap(result)
    },
    onSuccess: (_, { id }) => qc.invalidateQueries({ queryKey: ['admin', 'users', id, 'identities'] }),
  })
}

export const useDeactivateUser = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) =>
      api.POST('/api/identity/admin/users/{id}/deactivate', { params: { path: { id } } }).then(unwrap),
    onSuccess: () => invalidateUsers(qc),
  })
}

export const useActivateUser = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) =>
      api.POST('/api/identity/admin/users/{id}/activate', { params: { path: { id } } }).then(unwrap),
    onSuccess: () => invalidateUsers(qc),
  })
}

// ---- Lookup lists (task 014) ----

export type SimpleListKey = 'hearing-types' | 'party-roles' | 'summons-types' | 'document-types' | 'decision-results'

/** One row of any simple list; fields a list does not have are null. */
export interface SimpleListItem {
  code: string
  name: string
  sortOrder: number | null
  isOther: boolean | null
  reportGroup: string | null
  outcomeGroup: string | null
  sendsBackForRetrial: boolean | null
  /** party roles (task 053j): copied when the case continues at the next level */
  copyToNextLevel: boolean | null
  isActive: boolean
}

/** Form values for any simple list; each list sends only the fields it has. */
export interface SimpleItemInput {
  code: string
  name: string
  sortOrder: number
  isOther: boolean
  group: string
  sendsBackForRetrial: boolean
  copyToNextLevel: boolean
}

interface SimpleRowFields {
  code: string
  name: string
  isActive: boolean
  sortOrder?: number | string
  isOther?: boolean
  reportGroup?: string
  outcomeGroup?: string
  sendsBackForRetrial?: boolean
  copyToNextLevel?: boolean
}

const toItem = (r: SimpleRowFields): SimpleListItem => ({
  code: r.code,
  name: r.name,
  sortOrder: r.sortOrder === undefined ? null : Number(r.sortOrder),
  isOther: r.isOther ?? null,
  reportGroup: r.reportGroup ?? null,
  outcomeGroup: r.outcomeGroup ?? null,
  sendsBackForRetrial: r.sendsBackForRetrial ?? null,
  copyToNextLevel: r.copyToNextLevel ?? null,
  isActive: r.isActive,
})

interface SimpleListApi {
  list: () => Promise<SimpleListItem[]>
  create: (v: SimpleItemInput) => Promise<unknown>
  update: (code: string, v: SimpleItemInput) => Promise<unknown>
  setActive: (code: string, active: boolean) => Promise<unknown>
}

const simpleListApi: Record<SimpleListKey, SimpleListApi> = {
  'hearing-types': {
    list: () => api.GET('/api/reference/admin/hearing-types').then(unwrap).then((rows) => rows.map(toItem)),
    create: (v) =>
      api
        .POST('/api/reference/admin/hearing-types', {
          body: { code: v.code, name: v.name, sortOrder: v.sortOrder, isOther: v.isOther },
        })
        .then(unwrap),
    update: (code, v) =>
      api
        .PUT('/api/reference/admin/hearing-types/{code}', {
          params: { path: { code } },
          body: { name: v.name, sortOrder: v.sortOrder, isOther: v.isOther },
        })
        .then(unwrap),
    setActive: (code, active) =>
      active
        ? api.POST('/api/reference/admin/hearing-types/{code}/activate', { params: { path: { code } } }).then(unwrap)
        : api.POST('/api/reference/admin/hearing-types/{code}/deactivate', { params: { path: { code } } }).then(unwrap),
  },
  'party-roles': {
    list: () => api.GET('/api/reference/admin/party-roles').then(unwrap).then((rows) => rows.map(toItem)),
    create: (v) =>
      api
        .POST('/api/reference/admin/party-roles', {
          body: { code: v.code, name: v.name, reportGroup: v.group, sortOrder: v.sortOrder, copyToNextLevel: v.copyToNextLevel },
        })
        .then(unwrap),
    update: (code, v) =>
      api
        .PUT('/api/reference/admin/party-roles/{code}', {
          params: { path: { code } },
          body: { name: v.name, sortOrder: v.sortOrder, copyToNextLevel: v.copyToNextLevel },
        })
        .then(unwrap),
    setActive: (code, active) =>
      active
        ? api.POST('/api/reference/admin/party-roles/{code}/activate', { params: { path: { code } } }).then(unwrap)
        : api.POST('/api/reference/admin/party-roles/{code}/deactivate', { params: { path: { code } } }).then(unwrap),
  },
  'summons-types': {
    list: () => api.GET('/api/reference/admin/summons-types').then(unwrap).then((rows) => rows.map(toItem)),
    create: (v) => api.POST('/api/reference/admin/summons-types', { body: { code: v.code, name: v.name } }).then(unwrap),
    update: (code, v) =>
      api
        .PUT('/api/reference/admin/summons-types/{code}', { params: { path: { code } }, body: { name: v.name } })
        .then(unwrap),
    setActive: (code, active) =>
      active
        ? api.POST('/api/reference/admin/summons-types/{code}/activate', { params: { path: { code } } }).then(unwrap)
        : api.POST('/api/reference/admin/summons-types/{code}/deactivate', { params: { path: { code } } }).then(unwrap),
  },
  'document-types': {
    list: () => api.GET('/api/reference/admin/document-types').then(unwrap).then((rows) => rows.map(toItem)),
    create: (v) =>
      api
        .POST('/api/reference/admin/document-types', {
          body: { code: v.code, name: v.name, sortOrder: v.sortOrder, isOther: v.isOther },
        })
        .then(unwrap),
    update: (code, v) =>
      api
        .PUT('/api/reference/admin/document-types/{code}', {
          params: { path: { code } },
          body: { name: v.name, sortOrder: v.sortOrder, isOther: v.isOther },
        })
        .then(unwrap),
    setActive: (code, active) =>
      active
        ? api.POST('/api/reference/admin/document-types/{code}/activate', { params: { path: { code } } }).then(unwrap)
        : api.POST('/api/reference/admin/document-types/{code}/deactivate', { params: { path: { code } } }).then(unwrap),
  },
  'decision-results': {
    list: () => api.GET('/api/reference/admin/decision-results').then(unwrap).then((rows) => rows.map(toItem)),
    create: (v) =>
      api
        .POST('/api/reference/admin/decision-results', {
          body: {
            code: v.code,
            name: v.name,
            outcomeGroup: v.group,
            sendsBackForRetrial: v.sendsBackForRetrial,
            sortOrder: v.sortOrder,
            isOther: v.isOther,
          },
        })
        .then(unwrap),
    update: (code, v) =>
      api
        .PUT('/api/reference/admin/decision-results/{code}', {
          params: { path: { code } },
          body: { name: v.name, sortOrder: v.sortOrder, isOther: v.isOther },
        })
        .then(unwrap),
    setActive: (code, active) =>
      active
        ? api.POST('/api/reference/admin/decision-results/{code}/activate', { params: { path: { code } } }).then(unwrap)
        : api.POST('/api/reference/admin/decision-results/{code}/deactivate', { params: { path: { code } } }).then(unwrap),
  },
}

// A lookup change shows up in the admin table and in every picker that uses the public list.
const invalidateLookup = (qc: QueryClient, list: string, alsoAdmin: string[] = []) =>
  Promise.all([
    qc.invalidateQueries({ queryKey: adminKeys.lookup(list) }),
    qc.invalidateQueries({ queryKey: referenceKeys.list(list) }),
    ...alsoAdmin.map((other) => qc.invalidateQueries({ queryKey: adminKeys.lookup(other) })),
  ])

export const useSimpleList = (list: SimpleListKey) =>
  useQuery({ queryKey: adminKeys.lookup(list), queryFn: simpleListApi[list].list })

export const useSaveSimpleItem = (list: SimpleListKey) => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ code, input }: { code: string | null; input: SimpleItemInput }) =>
      code === null ? simpleListApi[list].create(input) : simpleListApi[list].update(code, input),
    onSuccess: () => invalidateLookup(qc, list),
  })
}

export const useSetSimpleItemActive = (list: SimpleListKey) => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ code, active }: { code: string; active: boolean }) => simpleListApi[list].setActive(code, active),
    onSuccess: () => invalidateLookup(qc, list),
  })
}

export type AdminCourt = components['schemas']['CourtAdminResponse']
export type CourtInput = components['schemas']['UpdateCourtRequest']
export type AdminJudge = components['schemas']['JudgeAdminResponse']
export type JudgeInput = components['schemas']['UpdateJudgeRequest']

export const useAdminCourts = (enabled = true) =>
  useQuery({
    queryKey: adminKeys.lookup('courts'),
    enabled,
    queryFn: () => api.GET('/api/reference/admin/courts').then(unwrap),
  })

/** Task 053n: the ids of the courts an active office covers (office_courts) — the courts list's "Mbulohet nga një zyrë". */
export const useCoveredCourts = () =>
  useQuery({
    queryKey: ['admin-offices', 'covered-courts'] as const,
    queryFn: () => api.GET('/api/identity/admin/covered-courts').then(unwrap),
  })

// Judges show their court's name, so a court change refreshes the judge list too.
export const useSaveCourt = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, body }: { id: number | null; body: CourtInput }) =>
      id === null
        ? api.POST('/api/reference/admin/courts', { body }).then(unwrap)
        : api.PUT('/api/reference/admin/courts/{id}', { params: { path: { id } }, body }).then(unwrap),
    onSuccess: () => invalidateLookup(qc, 'courts', ['judges']),
  })
}

export const useSetCourtActive = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, active }: { id: number; active: boolean }) =>
      active
        ? api.POST('/api/reference/admin/courts/{id}/activate', { params: { path: { id } } }).then(unwrap)
        : api.POST('/api/reference/admin/courts/{id}/deactivate', { params: { path: { id } } }).then(unwrap),
    onSuccess: () => invalidateLookup(qc, 'courts', ['judges']),
  })
}

/** One page of the judges list, with the total. */
export const useAdminJudges = (f: JudgeFilters, p: PageRequest) =>
  useQuery({
    queryKey: adminKeys.judgeList(f, p),
    placeholderData: keepPreviousData,
    // live search: a newer text aborts this request
    queryFn: ({ signal }) =>
      api
        .GET('/api/reference/admin/judges', {
          signal,
          params: {
            query: {
              q: f.q || undefined,
              active: activeParam(f.active),
              courtId: f.courtId ? Number(f.courtId) : undefined,
              after: p.cursor,
              limit: p.size,
            },
          },
        })
        .then(unwrap),
  })

export const useSaveJudge = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, body }: { id: number | null; body: JudgeInput }) =>
      id === null
        ? api.POST('/api/reference/admin/judges', { body }).then(unwrap)
        : api.PUT('/api/reference/admin/judges/{id}', { params: { path: { id } }, body }).then(unwrap),
    onSuccess: () => invalidateLookup(qc, 'judges'),
  })
}

export type AdminFileType = components['schemas']['FileTypeAdminResponse']
export type FileTypeInput = components['schemas']['UpdateFileTypeRequest']
export type AdminCodeFormat = components['schemas']['DossierCodeFormatAdminResponse']
export type CodeFormatInput = components['schemas']['CreateDossierCodeFormatRequest']

export const useAdminFileTypes = () =>
  useQuery({
    queryKey: adminKeys.lookup('file-types'),
    queryFn: () => api.GET('/api/reference/admin/file-types').then(unwrap),
  })

// The public list behind upload checks is /api/reference/allowed-file-types.
export const useSaveFileType = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, body }: { id: number | null; body: FileTypeInput }) =>
      id === null
        ? api.POST('/api/reference/admin/file-types', { body }).then(unwrap)
        : api.PUT('/api/reference/admin/file-types/{id}', { params: { path: { id } }, body }).then(unwrap),
    onSuccess: () =>
      Promise.all([
        qc.invalidateQueries({ queryKey: adminKeys.lookup('file-types') }),
        qc.invalidateQueries({ queryKey: referenceKeys.list('allowed-file-types') }),
      ]),
  })
}

export const useAdminCodeFormats = () =>
  useQuery({
    queryKey: adminKeys.lookup('dossier-code-formats'),
    queryFn: () => api.GET('/api/reference/admin/dossier-code-formats').then(unwrap),
  })

export const useCreateCodeFormat = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: CodeFormatInput) => api.POST('/api/reference/admin/dossier-code-formats', { body }).then(unwrap),
    onSuccess: () => qc.invalidateQueries({ queryKey: adminKeys.lookup('dossier-code-formats') }),
  })
}

export const useActivateCodeFormat = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: number) =>
      api
        .POST('/api/reference/admin/dossier-code-formats/{id}/activate', { params: { path: { id } } })
        .then(unwrap),
    onSuccess: () => qc.invalidateQueries({ queryKey: adminKeys.lookup('dossier-code-formats') }),
  })
}

export const useSetJudgeActive = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, active }: { id: number; active: boolean }) =>
      active
        ? api.POST('/api/reference/admin/judges/{id}/activate', { params: { path: { id } } }).then(unwrap)
        : api.POST('/api/reference/admin/judges/{id}/deactivate', { params: { path: { id } } }).then(unwrap),
    onSuccess: () => invalidateLookup(qc, 'judges'),
  })
}

// ---- Offices and institutions (task 015) ----

export type AdminOffice = components['schemas']['OfficeAdminResponse']
export type OfficeInput = components['schemas']['CreateOfficeRequest']
export type AdminInstitution = components['schemas']['InstitutionAdminResponse']
export type InstitutionInput = components['schemas']['CreateInstitutionRequest']
export type InstitutionSearchResult = components['schemas']['InstitutionSearchResult']

// Offices also feed the office picker of the Users page and the office names in the user list.
const invalidateOffices = (qc: QueryClient) =>
  Promise.all([
    qc.invalidateQueries({ queryKey: adminKeys.offices }),
    qc.invalidateQueries({ queryKey: adminKeys.users }),
  ])

const invalidateInstitutions = (qc: QueryClient) =>
  Promise.all([
    qc.invalidateQueries({ queryKey: adminKeys.institutions }),
    qc.invalidateQueries({ queryKey: ['institution-search'] }),
    qc.invalidateQueries({ queryKey: adminKeys.users }),
  ])

export const useSaveOffice = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ publicId, body }: { publicId: string | null; body: OfficeInput }) =>
      publicId === null
        ? api.POST('/api/identity/admin/offices', { body }).then(unwrap)
        : api
            .PUT('/api/identity/admin/offices/{publicId}', {
              params: { path: { publicId } },
              body: { name: body.name, officeType: body.officeType, parentOfficeId: body.parentOfficeId },
            })
            .then(unwrap),
    onSuccess: () => invalidateOffices(qc),
  })
}

export const useSetOfficeActive = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ publicId, active }: { publicId: string; active: boolean }) =>
      active
        ? api.POST('/api/identity/admin/offices/{publicId}/activate', { params: { path: { publicId } } }).then(unwrap)
        : api.POST('/api/identity/admin/offices/{publicId}/deactivate', { params: { path: { publicId } } }).then(unwrap),
    onSuccess: () => invalidateOffices(qc),
  })
}

export const useSetOfficeHead = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ publicId, userPublicId }: { publicId: string; userPublicId: string | null }) =>
      api
        .PUT('/api/identity/admin/offices/{publicId}/head', { params: { path: { publicId } }, body: { userPublicId } })
        .then(unwrap),
    onSuccess: () => invalidateOffices(qc),
  })
}

export type OfficeCourt = components['schemas']['OfficeCourtResponse']

/** Task 053c: every active court → office mapping ("Gjykatat që mbulon"). */
export const useOfficeCourts = () =>
  useQuery({
    queryKey: ['admin', 'office-courts'] as const,
    queryFn: () => api.GET('/api/identity/admin/office-courts').then(unwrap),
  })

/** Replaces the courts of an office (409 office.court_taken when another office holds one). */
export const useSetOfficeCourts = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ publicId, courtIds }: { publicId: string; courtIds: number[] }) =>
      api
        .PUT('/api/identity/admin/offices/{publicId}/courts', { params: { path: { publicId } }, body: { courtIds } })
        .then(unwrap),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin', 'office-courts'] }),
  })
}

/** Active users of the office with role OFFICE_HEAD — the only valid heads. */
export const useOfficeHeadCandidates = (officePublicId: string) =>
  useQuery({
    queryKey: adminKeys.headCandidates(officePublicId),
    queryFn: () =>
      api
        .GET('/api/identity/admin/users', {
          params: { query: { officeId: officePublicId, role: 'OFFICE_HEAD', active: true, limit: 200 } },
        })
        .then(unwrap)
        .then((page) => page.items),
  })

/** One page of the institutions list, with the total. */
export const useAdminInstitutionList = (f: InstitutionFilters, p: PageRequest) =>
  useQuery({
    queryKey: adminKeys.institutionList(f, p),
    placeholderData: keepPreviousData,
    // live search: a newer text aborts this request
    queryFn: ({ signal }) =>
      api
        .GET('/api/identity/admin/institutions', {
          signal,
          params: {
            query: {
              q: f.q || undefined,
              type: f.type || undefined,
              active: activeParam(f.active),
              parentId: f.parentId || undefined,
              institutionId: f.institutionId || undefined,
              after: p.cursor,
              limit: p.size,
            },
          },
        })
        .then(unwrap),
  })

export const useSaveInstitution = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ publicId, body }: { publicId: string | null; body: InstitutionInput }) =>
      publicId === null
        ? api.POST('/api/identity/admin/institutions', { body }).then(unwrap)
        : api
            .PUT('/api/identity/admin/institutions/{publicId}', { params: { path: { publicId } }, body })
            .then(unwrap),
    onSuccess: () => invalidateInstitutions(qc),
  })
}

export const useSetInstitutionActive = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ publicId, active }: { publicId: string; active: boolean }) =>
      active
        ? api
            .POST('/api/identity/admin/institutions/{publicId}/activate', { params: { path: { publicId } } })
            .then(unwrap)
        : api
            .POST('/api/identity/admin/institutions/{publicId}/deactivate', { params: { path: { publicId } } })
            .then(unwrap),
    onSuccess: () => invalidateInstitutions(qc),
  })
}
