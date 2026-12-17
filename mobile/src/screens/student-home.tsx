import { router } from "expo-router";
import { AlertTriangle, CalendarDays, CreditCard, PartyPopper } from "lucide-react-native";
import { pct, StatusPill } from "@/components/attendance";
import { Pressable, Text, View } from "react-native";
import { Avatar, Badge, Card, Empty, ErrorView, Muted, Screen, Skeleton } from "@/components/ui";
import { ExamsHomeCard } from "./exams";
import { FeesHomeCard } from "./fees";
import { TodayTimetableCard } from "./timetable";
import { CommunicationCard } from "./communication";
import { LibraryCard, TransportCard } from "./library-transport";
import { useFormat, useI18n } from "@/lib/i18n";
import { useStudentDashboard } from "@/lib/queries";
import { useTheme } from "@/lib/theme";
import type { CalendarEntry, StudentDashboard } from "@/lib/types";

export function greeting(t: (k: "goodMorning" | "goodAfternoon" | "goodEvening") => string) {
  const h = new Date().getHours();
  return h < 12 ? t("goodMorning") : h < 17 ? t("goodAfternoon") : t("goodEvening");
}

export function UpcomingList({ entries }: { entries: CalendarEntry[] }) {
  const { t } = useI18n();
  const f = useFormat();
  if (entries.length === 0) return <Muted>{t("noUpcoming")}</Muted>;
  return (
    <View className="gap-3">
      {entries.map((e) => (
        <View key={`${e.kind}-${e.id}`} className="flex-row items-center gap-3">
          <View className={`h-11 w-11 items-center justify-center rounded-xl ${e.kind === "holiday" ? "bg-amber-50 dark:bg-amber-900/40" : e.kind === "paper" || e.kind === "exam" ? "bg-violet-50 dark:bg-violet-900/40" : e.kind === "fee" ? "bg-rose-50 dark:bg-rose-900/40" : "bg-secondary-50 dark:bg-teal-900/40"}`}>
            <Text className="text-xs font-semibold text-ink dark:text-slate-100">{f.dayMonth(e.from)}</Text>
          </View>
          <View className="flex-1">
            <Text className="text-base text-ink dark:text-slate-100">{e.title}</Text>
            <Text className="text-xs text-slate-500">
              {t(e.kind === "holiday" ? "holiday" : e.kind === "paper" ? "examPaper" : e.kind === "exam" ? "exam" : e.kind === "fee" ? "feeDueKind" : "event")}{e.to !== e.from ? ` · ${f.dayMonth(e.from)} – ${f.dayMonth(e.to)}` : ` · ${f.weekday(e.from)}`}{e.detail ? ` · ${e.detail}` : ""}
            </Text>
          </View>
        </View>
      ))}
    </View>
  );
}

function ProfileCard({ d, onIdCard }: { d: StudentDashboard; onIdCard: () => void }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  return (
    <Card>
      <View className="flex-row items-center gap-4">
        <Avatar fileId={d.photoFileId} name={d.fullName} size={64} />
        <View className="flex-1 gap-1">
          <Text className="text-lg font-bold text-ink dark:text-white">{d.fullName}</Text>
          <Text className="text-sm text-slate-500">{d.className ? `${d.className} ${d.sectionName}` : "—"}{d.rollNumber ? ` · ${t("roll")} ${d.rollNumber}` : ""}</Text>
          <Text className="text-xs text-slate-500">{t("admissionNo")} {d.admissionNumber}{d.session ? ` · ${t("session")} ${d.session.sessionName}` : ""}</Text>
        </View>
        <Pressable onPress={onIdCard} accessibilityRole="button" accessibilityLabel={t("idCard")} className="items-center gap-1 rounded-xl bg-primary-50 p-2.5 dark:bg-primary-700/30">
          <CreditCard size={22} color={colors.primary} />
          <Text className="text-[10px] font-medium text-primary-700 dark:text-primary-100">{t("idCard")}</Text>
        </Pressable>
      </View>
      <View className="mt-4 flex-row items-center justify-between rounded-xl bg-slate-50 px-3 py-2.5 dark:bg-slate-800/60">
        <Text className="text-sm text-slate-500">{t("classTeacher")}</Text>
        <Text className="text-sm font-medium text-ink dark:text-slate-100">{d.classTeacherName ?? t("notAssigned")}</Text>
      </View>
    </Card>
  );
}

function AttendanceCard({ a, parent }: { a: NonNullable<StudentDashboard["attendance"]>; parent: boolean }) {
  const { t } = useI18n();
  const low = a.session.percentage != null && a.session.percentage < a.threshold;
  return (
    <Pressable onPress={() => router.push(parent ? "/parent/attendance" : "/student/attendance")} accessibilityRole="button">
      <Card title={t("attendance")} action={<StatusPill status={a.today} />}>
        <View className="flex-row gap-6">
          <View><Text className="text-2xl font-bold text-ink dark:text-white">{pct(a.month.percentage)}</Text><Muted>{t("thisMonth")}</Muted></View>
          <View><Text className={`text-2xl font-bold ${low ? "text-red-600" : "text-ink dark:text-white"}`}>{pct(a.session.percentage)}</Text><Muted>{t("thisSession")}</Muted></View>
        </View>
        {low && <View className="mt-3 flex-row items-center gap-2"><AlertTriangle size={16} color="#DC2626" /><Text className="flex-1 text-sm text-red-700 dark:text-red-300">{t("belowThreshold").replace("{n}", String(a.threshold))}</Text></View>}
        {a.pendingLeaveRequests > 0 && <Muted className="mt-2">{t("leaveRequests")}: {a.pendingLeaveRequests} {t("leave_Pending")}</Muted>}
      </Card>
    </Pressable>
  );
}

function HomeworkCardHome({ h, studentId }: { h: NonNullable<StudentDashboard["homework"]>; studentId?: string }) {
  const { t } = useI18n();
  return (
    <Card title={t("homework")} action={<Pressable onPress={() => router.push(studentId ? "/parent/homework" : "/student/homework")} accessibilityRole="link">
      <Text className="text-sm text-primary-700 dark:text-primary-100">{t("seeAll")}</Text></Pressable>}>
      <View className="flex-row gap-6">
        <View><Text className="text-2xl font-bold text-ink dark:text-white">{h.pending}</Text><Muted>{t("hw_todo")}</Muted></View>
        <View><Text className="text-2xl font-bold text-ink dark:text-white">{h.dueToday}</Text><Muted>{t("dueToday")}</Muted></View>
        <View><Text className={`text-2xl font-bold ${h.overdue ? "text-red-600" : "text-ink dark:text-white"}`}>{h.overdue}</Text><Muted>{t("hw_overdue")}</Muted></View>
      </View>
      {h.next.length > 0 && <View className="mt-3 gap-2">
        {h.next.map((x) => (
          <Pressable key={x.id} onPress={() => router.push({ pathname: "/homework/[id]", params: { id: x.id, ...(studentId ? { studentId } : {}) } })} accessibilityRole="button"
            className="flex-row items-center justify-between rounded-xl bg-slate-50 px-3 py-2.5 dark:bg-slate-800/60">
            <View className="flex-1"><Text className="text-sm font-medium text-ink dark:text-slate-100">{x.title}</Text><Text className="text-xs text-slate-500">{x.subjectName}</Text></View>
            <Text className="text-xs text-slate-500">{new Date(x.dueAt).toLocaleDateString(undefined, { day: "numeric", month: "short" })}</Text>
          </Pressable>))}
      </View>}
    </Card>
  );
}

/** Home for a student, and for a parent looking at one child (studentId given). */
export function StudentHome({ studentId, header }: { studentId?: string; header?: React.ReactNode }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  const q = useStudentDashboard(studentId);
  const d = q.data;
  const progress = d?.session && d.session.workingDaysTotal > 0 ? d.session.workingDaysSoFar / d.session.workingDaysTotal : 0;

  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      {header}
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !d ? (
        <View className="gap-4"><Skeleton className="h-36" /><Skeleton className="h-24" /><Skeleton className="h-48" /></View>
      ) : (
        <>
          <Muted>{greeting(t)} 👋</Muted>
          <ProfileCard d={d} onIdCard={() => router.push({ pathname: "/id-card", params: { studentId: d.studentId } })} />

          {d.todayIsHoliday && (
            <View className="flex-row items-center gap-3 rounded-2xl bg-amber-50 p-4 dark:bg-amber-900/30">
              <PartyPopper size={22} color="#B45309" />
              <Text className="flex-1 text-base text-amber-900 dark:text-amber-100">{t("todayHoliday")}: {d.todayHolidayName}</Text>
            </View>
          )}

          {!d.todayIsHoliday && <TodayTimetableCard studentId={d.studentId} />}

          <CommunicationCard />

          <TransportCard studentId={d.studentId} />
          <LibraryCard studentId={d.studentId} />

          {d.session && (
            <Card title={t("session")} action={<Badge tone="blue">{d.session.sessionName}</Badge>}>
              <Text className="text-sm text-slate-500">{d.session.workingDaysSoFar} {t("of")} {d.session.workingDaysTotal} {t("schoolDaysSoFar")}</Text>
              <View className="mt-2 h-2 overflow-hidden rounded-full bg-slate-100 dark:bg-slate-800">
                <View className="h-2 rounded-full bg-secondary-600" style={{ width: `${Math.round(progress * 100)}%` }} />
              </View>
            </Card>
          )}

          {d.attendance && <AttendanceCard a={d.attendance} parent={!!studentId} />}

          {d.homework && <HomeworkCardHome h={d.homework} studentId={studentId} />}

          <View className="gap-3">
            {d.exams && <ExamsHomeCard e={d.exams} studentId={d.studentId} parent={!!studentId} />}
            {d.fees && <FeesHomeCard f={d.fees} studentId={d.studentId} />}
          </View>

          <Card title={t("upcoming")} action={
            <Pressable onPress={() => router.push({ pathname: "/calendar", params: { studentId: d.studentId } })} accessibilityRole="link" className="flex-row items-center gap-1">
              <CalendarDays size={16} color={colors.primary} /><Text className="text-sm text-primary-700 dark:text-primary-100">{t("seeAll")}</Text>
            </Pressable>}>
            <UpcomingList entries={d.upcoming.slice(0, 5)} />
          </Card>

        </>
      )}
      {!q.isLoading && !d && !q.isError && <Empty title={t("noChildren")} />}
    </Screen>
  );
}
