import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import * as Location from "expo-location";
import { router, Stack, useLocalSearchParams } from "expo-router";
import { AlertTriangle, CheckCheck, LogIn, LogOut, Plus } from "lucide-react-native";
import { useState } from "react";
import { Pressable, Text, View } from "react-native";
import { CYCLE, Legend, LeavePill, monthBounds, MonthCalendar, pct, StatusPill, TONE, useRange } from "@/components/attendance";
import { Avatar, Badge, Button, Card, Divider, Empty, ErrorView, Input, Muted, Row, Screen, Skeleton, Stat } from "@/components/ui";
import { api, ApiError } from "@/lib/api";
import { useFormat, useI18n } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import type {
  AttendanceSheet, AttendanceStatus, LeaveTypeItem, MyLeave, MyStaffDay, Paged, SectionsForDate, StudentAttendanceSummary, StudentLeaveItem,
} from "@/lib/types";

const errText = (e: unknown) => (e instanceof Error ? e.message : String(e));

// =====================================================================
// Student / parent
// =====================================================================

/** Month calendar, percentages and leave requests for one student. Parents can apply for leave. */
export function StudentAttendanceScreen({ studentId, header, canApply }: { studentId?: string; header?: React.ReactNode; canApply?: boolean }) {
  const { t, locale } = useI18n();
  const range = useRange();
  const now = new Date();
  const [ym, setYm] = useState({ y: now.getFullYear(), m: now.getMonth() });
  const { from, to } = monthBounds(ym.y, ym.m);
  const summary = useQuery({
    queryKey: ["att-summary", studentId ?? "me", from], enabled: !!studentId,
    queryFn: () => api.get<StudentAttendanceSummary>(`/attendance/students/${studentId}?from=${from}&to=${to}`),
  });
  const leave = useQuery({
    queryKey: ["student-leave", studentId], enabled: !!studentId,
    queryFn: () => api.get<Paged<StudentLeaveItem>>(`/attendance/leave-requests?studentId=${studentId}&pageSize=20`),
  });
  const qc = useQueryClient();
  const cancel = useMutation({
    mutationFn: (id: string) => api.post(`/attendance/leave-requests/${id}/cancel`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["student-leave"] }),
  });
  const s = summary.data;
  const shift = (n: number) => setYm(({ y, m }) => { const d = new Date(y, m + n, 1); return { y: d.getFullYear(), m: d.getMonth() }; });
  const title = new Date(ym.y, ym.m, 1).toLocaleDateString(locale, { month: "long", year: "numeric" });
  const low = s?.session.percentage != null && s.session.percentage < s.threshold;

  return (
    <Screen refreshing={summary.isRefetching} onRefresh={() => { void summary.refetch(); void leave.refetch(); }}>
      {header}
      {summary.isError ? <ErrorView error={summary.error} onRetry={() => void summary.refetch()} /> : !s ? (
        <View className="gap-4"><Skeleton className="h-24" /><Skeleton className="h-72" /></View>
      ) : (
        <>
          <View className="flex-row gap-3">
            <Stat value={pct(s.range.percentage)} label={t("thisMonth")} />
            <Stat value={pct(s.session.percentage)} label={t("thisSession")} />
            <Stat value={s.session.absent} label={t("att_Absent")} />
          </View>
          {low && (
            <View className="flex-row items-center gap-2 rounded-2xl bg-red-50 p-3 dark:bg-red-950/40">
              <AlertTriangle size={18} color="#DC2626" />
              <Text className="flex-1 text-sm text-red-800 dark:text-red-200">{t("belowThreshold").replace("{n}", String(s.threshold))}</Text>
            </View>
          )}
          <Card>
            <MonthCalendar days={s.days} title={title} onPrev={() => shift(-1)} onNext={() => shift(1)} />
            <View className="mt-3"><Legend /></View>
            <Muted className="mt-2">{s.range.marked} {t("daysMarked")} · {t("att_Present")} {s.range.present + s.range.late} · {t("att_HalfDay")} {s.range.halfDay} · {t("att_Leave")} {s.range.leave}</Muted>
          </Card>
        </>
      )}
      <Card title={t("leaveRequests")} action={canApply && studentId ? (
        <Pressable onPress={() => router.push({ pathname: "/leave-apply", params: { studentId } })} accessibilityRole="button" className="flex-row items-center gap-1">
          <Plus size={16} color="#2563EB" /><Text className="text-sm font-medium text-primary-700 dark:text-primary-100">{t("applyLeave")}</Text>
        </Pressable>) : undefined}>
        {leave.isError ? <ErrorView error={leave.error} /> : !leave.data ? <Skeleton className="h-16" /> : leave.data.items.length === 0 ? <Muted>{t("noLeaveRequests")}</Muted> : (
          leave.data.items.map((l, i) => (
            <View key={l.id}>
              {i > 0 && <Divider />}
              <View className="gap-1 py-3">
                <View className="flex-row items-center justify-between"><Text className="text-base font-medium text-ink dark:text-slate-100">{range(l.fromDate, l.toDate)}</Text><LeavePill status={l.status} /></View>
                <Muted>{l.reason} · {l.days} {t("schoolDays")}</Muted>
                {l.reviewComment ? <Muted>“{l.reviewComment}” — {l.reviewedByName}</Muted> : null}
                {l.canCancel && <Pressable onPress={() => cancel.mutate(l.id)} accessibilityRole="button"><Text className="text-sm text-red-600">{t("cancelRequest")}</Text></Pressable>}
              </View>
            </View>
          ))
        )}
      </Card>
    </Screen>
  );
}

/** Pick dates on a calendar, give a reason, send. Used for student leave (parent) and staff leave. */
function DateRangePicker({ value, onChange }: { value: { from?: string; to?: string }; onChange: (v: { from?: string; to?: string }) => void }) {
  const { t, locale } = useI18n();
  const now = new Date();
  const [ym, setYm] = useState({ y: now.getFullYear(), m: now.getMonth() });
  const { from } = monthBounds(ym.y, ym.m);
  const count = new Date(ym.y, ym.m + 1, 0).getDate();
  const days = Array.from({ length: count }, (_, i) => {
    const d = new Date(ym.y, ym.m, i + 1);
    return { date: `${from.slice(0, 8)}${String(i + 1).padStart(2, "0")}`, kind: d.getDay() === 0 ? ("weekend" as const) : undefined };
  });
  const pick = (d: string) => {
    if (!value.from || value.to || d < value.from) onChange({ from: d, to: undefined });
    else onChange({ from: value.from, to: d });
  };
  const shift = (n: number) => setYm(({ y, m }) => { const d = new Date(y, m + n, 1); return { y: d.getFullYear(), m: d.getMonth() }; });
  return (
    <Card>
      <MonthCalendar days={days} title={new Date(ym.y, ym.m, 1).toLocaleDateString(locale, { month: "long", year: "numeric" })}
        onPrev={() => shift(-1)} onNext={() => shift(1)} onPick={pick} selected={value} />
      <Muted className="mt-2">{t("pickDates")}</Muted>
    </Card>
  );
}

export function ApplyStudentLeaveScreen() {
  const { t } = useI18n();
  const range = useRange();
  const { studentId } = useLocalSearchParams<{ studentId: string }>();
  const [dates, setDates] = useState<{ from?: string; to?: string }>({});
  const [reason, setReason] = useState("");
  const qc = useQueryClient();
  const send = useMutation({
    mutationFn: () => api.post<StudentLeaveItem>("/attendance/leave-requests", { studentId, fromDate: dates.from, toDate: dates.to ?? dates.from, reason }),
    onSuccess: async () => { await qc.invalidateQueries({ queryKey: ["student-leave"] }); await qc.invalidateQueries({ queryKey: ["student-dashboard"] }); router.back(); },
  });
  return (
    <Screen>
      <Stack.Screen options={{ title: t("applyLeave") }} />
      <DateRangePicker value={dates} onChange={setDates} />
      {dates.from && <Body>{t("from")}–{t("to")}: {range(dates.from, dates.to ?? dates.from)}</Body>}
      <Input label={t("reason")} value={reason} onChangeText={setReason} multiline className="h-24 py-3" maxLength={500} />
      {send.error && <Text className="text-sm text-red-600">{errText(send.error)}</Text>}
      <Button title={t("submit")} loading={send.isPending} disabled={!dates.from || !reason.trim()} onPress={() => send.mutate()} />
    </Screen>
  );
}

function Body({ children }: { children: React.ReactNode }) {
  return <Text className="text-base text-ink dark:text-slate-100">{children}</Text>;
}

// =====================================================================
// Teacher
// =====================================================================

type Tab = "mark" | "requests" | "me";

export function TeacherAttendanceScreen() {
  const { t } = useI18n();
  const [tab, setTab] = useState<Tab>("mark");
  return (
    <Screen>
      <View className="flex-row rounded-xl border border-slate-200 bg-white p-1 dark:border-slate-800 dark:bg-slate-900" accessibilityRole="tablist">
        {(["mark", "requests", "me"] as Tab[]).map((k) => (
          <Pressable key={k} onPress={() => setTab(k)} accessibilityRole="tab" accessibilityState={{ selected: tab === k }}
            className={`flex-1 items-center rounded-lg py-2 ${tab === k ? "bg-primary-600" : ""}`}>
            <Text className={`text-sm font-medium ${tab === k ? "text-white" : "text-slate-600 dark:text-slate-300"}`}>{t(k)}</Text>
          </Pressable>
        ))}
      </View>
      {tab === "mark" ? <MarkList /> : tab === "requests" ? <Requests /> : <MyStaff />}
    </Screen>
  );
}

function MarkList() {
  const { t } = useI18n();
  const f = useFormat();
  const q = useQuery({ queryKey: ["att-sections", "today"], queryFn: () => api.get<SectionsForDate>("/attendance/sections") });
  const d = q.data;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  if (!d) return <Skeleton className="h-40" />;
  if (!d.isWorkingDay) return <Empty title={d.holidayName ? `${t("todayHoliday")}: ${d.holidayName}` : t("todayHoliday")} />;
  const mine = d.sections.filter((s) => s.canMark && s.strength > 0);
  return (
    <Card title={`${t("attendanceToday")} · ${f.date(d.date)}`}>
      {mine.length === 0 ? <Muted>{t("nothingToMark")}</Muted> : mine.map((s, i) => (
        <View key={s.sectionId}>
          {i > 0 && <Divider />}
          <Row title={`${s.className} ${s.sectionName}`}
            subtitle={s.marked ? `${t("att_Present")} ${s.present + s.late + s.halfDay} · ${t("att_Absent")} ${s.absent} · ${t("att_Leave")} ${s.onLeave}` : `${s.strength} ${t("students")}`}
            right={<Badge tone={s.marked ? "green" : "amber"}>{s.marked ? t("marked") : t("notMarked")}</Badge>}
            onPress={() => router.push({ pathname: "/register/[id]", params: { id: s.sectionId, title: `${s.className} ${s.sectionName}`, period: d.mode === "PeriodWise" ? "1" : "0" } })} />
        </View>
      ))}
    </Card>
  );
}

function Requests() {
  const { t } = useI18n();
  const range = useRange();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ["student-leave", "review"], queryFn: () => api.get<Paged<StudentLeaveItem>>("/attendance/leave-requests?status=Pending&pageSize=50") });
  const [rejecting, setRejecting] = useState<string | null>(null);
  const [comment, setComment] = useState("");
  const act = useMutation({
    mutationFn: ({ id, approve }: { id: string; approve: boolean }) => api.post(`/attendance/leave-requests/${id}/${approve ? "approve" : "reject"}`, { comment: comment || null }),
    onSuccess: async () => { setRejecting(null); setComment(""); await qc.invalidateQueries({ queryKey: ["student-leave"] }); await qc.invalidateQueries({ queryKey: ["teacher-dashboard"] }); },
  });
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  if (!q.data) return <Skeleton className="h-40" />;
  const items = q.data.items.filter((i) => i.canReview);
  if (items.length === 0) return <Empty title={t("noLeaveRequests")} />;
  return (
    <View className="gap-3">
      {items.map((l) => (
        <Card key={l.id}>
          <Text className="text-base font-semibold text-ink dark:text-slate-100">{l.studentName}</Text>
          <Muted>{l.className} {l.sectionName}{l.rollNumber ? ` · ${t("roll")} ${l.rollNumber}` : ""}</Muted>
          <Text className="mt-2 text-base text-ink dark:text-slate-100">{range(l.fromDate, l.toDate)} · {l.days} {t("schoolDays")}</Text>
          <Muted>{l.reason} — {l.appliedByName}</Muted>
          {rejecting === l.id ? (
            <View className="mt-3 gap-2">
              <Input label={t("rejectReason")} value={comment} onChangeText={setComment} />
              <View className="flex-row gap-2">
                <Button className="flex-1" variant="secondary" title={t("cancel")} onPress={() => setRejecting(null)} />
                <Button className="flex-1" variant="danger" title={t("reject")} disabled={!comment.trim()} loading={act.isPending} onPress={() => act.mutate({ id: l.id, approve: false })} />
              </View>
            </View>
          ) : (
            <View className="mt-3 flex-row gap-2">
              <Button className="flex-1" variant="secondary" title={t("reject")} onPress={() => { setComment(""); setRejecting(l.id); }} />
              <Button className="flex-1" title={t("approve")} loading={act.isPending} onPress={() => act.mutate({ id: l.id, approve: true })} />
            </View>
          )}
          {act.error && act.variables?.id === l.id && <Text className="mt-2 text-sm text-red-600">{errText(act.error)}</Text>}
        </Card>
      ))}
    </View>
  );
}

async function currentLocation(needed: boolean): Promise<{ latitude: number | null; longitude: number | null }> {
  if (!needed) return { latitude: null, longitude: null };
  const perm = await Location.requestForegroundPermissionsAsync();
  if (perm.status !== "granted") return { latitude: null, longitude: null };
  const pos = await Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.Balanced });
  return { latitude: pos.coords.latitude, longitude: pos.coords.longitude };
}

function MyStaff() {
  const { t, locale } = useI18n();
  const range = useRange();
  const qc = useQueryClient();
  const day = useQuery({ queryKey: ["me-staff"], queryFn: () => api.get<MyStaffDay>("/me/staff") });
  const leave = useQuery({ queryKey: ["me-leave"], queryFn: () => api.get<MyLeave>("/me/leave") });
  const punch = useMutation({
    mutationFn: async (kind: "check-in" | "check-out") => api.post<MyStaffDay>(`/me/staff/${kind}`, await currentLocation(!!day.data?.needsLocation)),
    onSuccess: (d) => qc.setQueryData(["me-staff"], d),
  });
  const cancel = useMutation({ mutationFn: (id: string) => api.post(`/me/leave/${id}/cancel`), onSuccess: () => qc.invalidateQueries({ queryKey: ["me-leave"] }) });
  const d = day.data;
  if (day.isError) return <ErrorView error={day.error} onRetry={() => void day.refetch()} />;
  if (!d) return <Skeleton className="h-40" />;
  const today = new Date(`${d.today}T00:00:00`);
  return (
    <View className="gap-4">
      <Card title={t("today")} action={<StatusPill status={d.status} />}>
        {!d.isWorkingDay ? <Muted>{d.holidayName ?? t("todayHoliday")}</Muted> : (
          <View className="gap-3">
            <Text className="text-base text-ink dark:text-slate-100">
              {d.checkIn ? `${t("checkedIn")} ${d.checkIn.slice(0, 5)}` : t("notCheckedIn")}{d.checkOut ? ` · ${t("checkedOut")} ${d.checkOut.slice(0, 5)}` : ""}
            </Text>
            {d.leaveToday && <Badge tone="blue">{t("onLeaveToday")}: {d.leaveToday}</Badge>}
            {d.selfCheckInEnabled ? (
              !d.checkIn ? <Button title={t("checkIn")} icon={<LogIn size={18} color="#fff" />} loading={punch.isPending} onPress={() => punch.mutate("check-in")} />
                : !d.checkOut ? <Button variant="secondary" title={t("checkOut")} icon={<LogOut size={18} color="#2563EB" />} loading={punch.isPending} onPress={() => punch.mutate("check-out")} /> : null
            ) : <Muted>{t("officeMarks")}</Muted>}
            {d.needsLocation && <Muted>{t("needLocation")}</Muted>}
            {punch.error && <Text className="text-sm text-red-600">{errText(punch.error)}</Text>}
          </View>
        )}
      </Card>
      <Card title={t("leaveBalance")} action={leave.data && (
        <Pressable onPress={() => router.push("/staff-leave-apply")} accessibilityRole="button" className="flex-row items-center gap-1">
          <Plus size={16} color="#2563EB" /><Text className="text-sm font-medium text-primary-700 dark:text-primary-100">{t("applyLeave")}</Text>
        </Pressable>)}>
        <View className="flex-row flex-wrap gap-2">
          {d.balances.map((b) => (
            <View key={b.leaveTypeId} className="min-w-[22%] flex-1 rounded-xl bg-slate-50 p-2.5 dark:bg-slate-800/60">
              <Text className="text-xs text-slate-500">{b.code}</Text>
              <Text className="text-lg font-bold text-ink dark:text-white">{b.available ?? "∞"}</Text>
              {b.pending > 0 && <Text className="text-[10px] text-amber-600">{b.pending} {t("leave_Pending")}</Text>}
            </View>
          ))}
        </View>
      </Card>
      <Card>
        <MonthCalendar days={d.month} title={today.toLocaleDateString(locale, { month: "long", year: "numeric" })} />
        <View className="mt-3"><Legend /></View>
      </Card>
      <Card title={t("myApplications")}>
        {!leave.data ? <Skeleton className="h-12" /> : leave.data.applications.length === 0 ? <Muted>{t("noLeaveRequests")}</Muted> : leave.data.applications.map((a, i) => (
          <View key={a.id}>
            {i > 0 && <Divider />}
            <View className="gap-1 py-3">
              <View className="flex-row items-center justify-between"><Text className="text-base font-medium text-ink dark:text-slate-100">{a.leaveCode} · {range(a.fromDate, a.toDate)}</Text><LeavePill status={a.status} /></View>
              <Muted>{a.isHalfDay ? t("halfDay") : `${a.days} ${t("schoolDays")}`} · {a.reason}</Muted>
              {a.reviewComment ? <Muted>“{a.reviewComment}”</Muted> : null}
              {a.canCancel && <Pressable onPress={() => cancel.mutate(a.id)} accessibilityRole="button"><Text className="text-sm text-red-600">{t("cancelRequest")}</Text></Pressable>}
            </View>
          </View>
        ))}
      </Card>
    </View>
  );
}

export function ApplyStaffLeaveScreen() {
  const { t } = useI18n();
  const range = useRange();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ["me-leave"], queryFn: () => api.get<MyLeave>("/me/leave") });
  const [typeId, setTypeId] = useState<string | null>(null);
  const [dates, setDates] = useState<{ from?: string; to?: string }>({});
  const [half, setHalf] = useState(false);
  const [reason, setReason] = useState("");
  const type: LeaveTypeItem | undefined = q.data?.leaveTypes.find((x) => x.id === (typeId ?? q.data?.leaveTypes[0]?.id));
  const bal = q.data?.balances.find((b) => b.leaveTypeId === type?.id);
  const send = useMutation({
    mutationFn: () => api.post("/me/leave", { leaveTypeId: type!.id, fromDate: dates.from, toDate: half ? dates.from : dates.to ?? dates.from, isHalfDay: half, reason }),
    onSuccess: async () => { await qc.invalidateQueries({ queryKey: ["me-leave"] }); await qc.invalidateQueries({ queryKey: ["me-staff"] }); router.back(); },
  });
  return (
    <Screen>
      <Stack.Screen options={{ title: t("applyLeave") }} />
      {q.isError ? <ErrorView error={q.error} /> : !q.data ? <Skeleton className="h-40" /> : (
        <>
          <Card title={t("leaveType")}>
            <View className="flex-row flex-wrap gap-2">
              {q.data.leaveTypes.map((x) => (
                <Pressable key={x.id} onPress={() => { setTypeId(x.id); setHalf(false); }} accessibilityRole="radio" accessibilityState={{ selected: x.id === type?.id }}
                  className={`rounded-full border px-3 py-1.5 ${x.id === type?.id ? "border-primary-600 bg-primary-50 dark:bg-primary-700/30" : "border-slate-300 dark:border-slate-700"}`}>
                  <Text className="text-sm text-ink dark:text-slate-100">{x.name}</Text>
                </Pressable>
              ))}
            </View>
            {bal && <Muted className="mt-2">{bal.available == null ? t("noLimit") : `${bal.available} ${t("available")}`}</Muted>}
          </Card>
          <DateRangePicker value={dates} onChange={setDates} />
          {dates.from && <Body>{range(dates.from, half ? dates.from : dates.to ?? dates.from)}</Body>}
          {type?.allowHalfDay && (
            <Pressable onPress={() => setHalf((h) => !h)} accessibilityRole="checkbox" accessibilityState={{ checked: half }} className="flex-row items-center gap-2">
              <View className={`h-5 w-5 items-center justify-center rounded border ${half ? "border-primary-600 bg-primary-600" : "border-slate-400"}`}>{half && <CheckCheck size={14} color="#fff" />}</View>
              <Body>{t("halfDay")}</Body>
            </Pressable>
          )}
          <Input label={t("reason")} value={reason} onChangeText={setReason} multiline className="h-24 py-3" maxLength={500} />
          {send.error && <Text className="text-sm text-red-600">{errText(send.error)}</Text>}
          <Button title={t("submit")} loading={send.isPending} disabled={!type || !dates.from || !reason.trim()} onPress={() => send.mutate()} />
        </>
      )}
    </Screen>
  );
}

// =====================================================================
// Register (teacher marks a section)
// =====================================================================

export function RegisterScreen() {
  const { id, title, period } = useLocalSearchParams<{ id: string; title?: string; period?: string }>();
  const requested = Number(period ?? 0);
  const settings = useQuery({ queryKey: ["att-sections", "today"], queryFn: () => api.get<SectionsForDate>("/attendance/sections") });
  // Period-wise schools mark per period; open period 1 when no period was given.
  const p = settings.data?.mode === "PeriodWise" && requested === 0 ? 1 : requested;
  const q = useQuery({ queryKey: ["att-sheet", id, p], enabled: !!settings.data, queryFn: () => api.get<AttendanceSheet>(`/attendance/register?sectionId=${id}&period=${p}`) });
  return (
    <>
      <Stack.Screen options={{ title: title ?? "" }} />
      {q.isError ? <Screen><ErrorView error={q.error} onRetry={() => void q.refetch()} /></Screen>
        : !q.data ? <Screen><Skeleton className="h-16" /><Skeleton className="h-96" /></Screen>
        : <RegisterEditor key={`${p}-${q.data.markedAt ?? "new"}`} s={q.data} />}
    </>
  );
}

function RegisterEditor({ s }: { s: AttendanceSheet }) {
  const { t } = useI18n();
  const f = useFormat();
  const { colors } = useTheme();
  const qc = useQueryClient();
  const [marks, setMarks] = useState<Record<string, AttendanceStatus>>(() => Object.fromEntries(s.students.map((r) => [r.studentId, r.status ?? r.suggested])));
  const [reason, setReason] = useState("");
  const [subject, setSubject] = useState(s.subjectId ?? s.subjects[0]?.subjectId ?? null);
  const counts = Object.values(marks).reduce<Record<string, number>>((a, v) => ({ ...a, [v]: (a[v] ?? 0) + 1 }), {});
  const save = useMutation({
    mutationFn: () => api.post<AttendanceSheet>("/attendance/register", {
      sectionId: s.sectionId, date: s.date, periodNumber: s.periodNumber, subjectId: s.mode === "PeriodWise" ? subject : null, reason: reason || null,
      entries: s.students.map((r) => ({ studentId: r.studentId, status: marks[r.studentId], arrivalTime: null, remarks: null })),
    }),
    onSuccess: async (sheet) => {
      qc.setQueryData(["att-sheet", s.sectionId, s.periodNumber], sheet);
      await Promise.all([qc.invalidateQueries({ queryKey: ["att-sections"] }), qc.invalidateQueries({ queryKey: ["teacher-dashboard"] })]);
      router.back();
    },
  });
  const cycle = (id: string) => setMarks((m) => ({ ...m, [id]: CYCLE[(CYCLE.indexOf(m[id]) + 1) % CYCLE.length] }));

  return (
    <Screen>
      <View className="flex-row items-center justify-between">
        <Text className="text-base font-semibold text-ink dark:text-slate-100">{f.date(s.date)}{s.periodNumber > 0 ? ` · P${s.periodNumber}` : ""}</Text>
        <Badge tone={s.isMarked ? "green" : "amber"}>{s.isMarked ? `${t("marked")}${s.markedByName ? ` · ${s.markedByName}` : ""}` : t("notMarkedYet")}</Badge>
      </View>
      {!s.canEdit && s.lockedReason && (
        <View className="flex-row items-center gap-2 rounded-2xl bg-amber-50 p-3 dark:bg-amber-900/30">
          <AlertTriangle size={18} color="#B45309" /><Text className="flex-1 text-sm text-amber-900 dark:text-amber-100">{s.lockedReason}</Text>
        </View>
      )}
      {s.mode === "PeriodWise" && (
        <View className="flex-row flex-wrap gap-2">
          {Array.from({ length: s.periodsPerDay }, (_, i) => i + 1).map((n) => (
            <Pressable key={n} onPress={() => router.setParams({ period: String(n) })} accessibilityRole="button" accessibilityState={{ selected: n === s.periodNumber }}
              className={`h-9 w-9 items-center justify-center rounded-lg border ${n === s.periodNumber ? "border-primary-600 bg-primary-600" : "border-slate-300 dark:border-slate-700"}`}>
              <Text className={n === s.periodNumber ? "font-semibold text-white" : "text-ink dark:text-slate-100"}>{n}</Text>
            </Pressable>
          ))}
        </View>
      )}
      {s.mode === "PeriodWise" && s.subjects.length > 0 && (
        <View className="flex-row flex-wrap gap-2">
          {s.subjects.map((x) => (
            <Pressable key={x.subjectId} disabled={!s.canEdit} onPress={() => setSubject(x.subjectId)} accessibilityRole="radio" accessibilityState={{ selected: subject === x.subjectId }}
              className={`rounded-full border px-3 py-1 ${subject === x.subjectId ? "border-primary-600 bg-primary-50" : "border-slate-300 dark:border-slate-700"}`}>
              <Text className="text-sm text-ink dark:text-slate-100">{x.name}</Text>
            </Pressable>
          ))}
        </View>
      )}
      <View className="flex-row flex-wrap gap-2">
        {(["Present", "Absent", "Late", "HalfDay", "Leave"] as AttendanceStatus[]).map((k) => (
          <View key={k} className={`rounded-full px-2.5 py-1 ${TONE[k].bg}`}><Text className="text-xs font-semibold text-white">{t(`attShort_${k}`)} {counts[k] ?? 0}</Text></View>
        ))}
      </View>
      {s.canEdit && <Muted>{t("tapToChange")}</Muted>}
      <Card className="p-0">
        {s.students.map((r, i) => {
          const st = marks[r.studentId];
          return (
            <View key={r.studentId}>
              {i > 0 && <Divider />}
              <Pressable disabled={!s.canEdit} onPress={() => cycle(r.studentId)} accessibilityRole="button"
                accessibilityLabel={`${r.fullName}: ${t(`att_${st}`)}`} className="flex-row items-center gap-3 px-4 py-2.5 active:opacity-70">
                <Text className="w-6 text-sm text-slate-400">{r.rollNumber ?? ""}</Text>
                <Avatar fileId={r.photoFileId} name={r.fullName} size={34} />
                <View className="flex-1">
                  <Text className="text-base text-ink dark:text-slate-100">{r.fullName}</Text>
                  {r.onApprovedLeave && <Text className="text-xs text-sky-600">{t("leave_Approved")}</Text>}
                </View>
                <View className={`h-9 min-w-12 items-center justify-center rounded-lg px-2 ${TONE[st].bg}`}>
                  <Text className="text-sm font-bold text-white">{t(`attShort_${st}`)}</Text>
                </View>
              </Pressable>
            </View>
          );
        })}
      </Card>
      {s.canEdit && (
        <>
          <Button variant="secondary" title={t("allPresent")} icon={<CheckCheck size={18} color={colors.primary} />}
            onPress={() => setMarks(Object.fromEntries(s.students.map((r) => [r.studentId, r.onApprovedLeave ? "Leave" : "Present"])))} />
          {s.needsReason && <Input label={t("reasonForChange")} hint={t("reasonHint")} value={reason} onChangeText={setReason} />}
          {save.error && <Text className="text-sm text-red-600">{save.error instanceof ApiError ? save.error.message : errText(save.error)}</Text>}
          <Button title={s.isMarked ? t("saveChanges") : t("submit")} loading={save.isPending} disabled={s.needsReason && !reason.trim()} onPress={() => save.mutate()} />
        </>
      )}
    </Screen>
  );
}
