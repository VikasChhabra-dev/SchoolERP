import { router } from "expo-router";
import { CalendarDays, PartyPopper, Users } from "lucide-react-native";
import { Pressable, Text, View } from "react-native";
import { Avatar, Badge, Card, Divider, Empty, ErrorView, Loading, Muted, Row, Screen, Skeleton, Stat } from "@/components/ui";
import { TodayTimetableCard } from "./timetable";
import { CommunicationCard } from "./communication";
import { LibraryCard } from "./library-transport";
import { useI18n } from "@/lib/i18n";
import { useTeacherDashboard } from "@/lib/queries";
import { useTheme } from "@/lib/theme";
import type { TeachingSection } from "@/lib/types";
import { MarksHomeCard } from "./exams";
import { greeting, UpcomingList } from "./student-home";

const openRoster = (s: TeachingSection) =>
  router.push({ pathname: "/section/[id]", params: { id: s.sectionId, title: `${s.className} ${s.sectionName}` } });

export function TeacherHome() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const q = useTeacherDashboard();
  const d = q.data;
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !d ? (
        <View className="gap-4"><Skeleton className="h-24" /><Skeleton className="h-20" /><Skeleton className="h-48" /></View>
      ) : (
        <>
          <View className="flex-row items-center gap-3">
            <Avatar fileId={d.photoFileId} name={d.fullName} size={52} />
            <View className="flex-1">
              <Muted>{greeting(t)} 👋</Muted>
              <Text className="text-xl font-bold text-ink dark:text-white">{d.fullName}</Text>
              <Muted>{d.employeeCode}{d.sessionName ? ` · ${t("session")} ${d.sessionName}` : ""}</Muted>
            </View>
          </View>
          {d.todayIsHoliday && (
            <View className="flex-row items-center gap-3 rounded-2xl bg-amber-50 p-4 dark:bg-amber-900/30">
              <PartyPopper size={22} color="#B45309" /><Text className="flex-1 text-base text-amber-900 dark:text-amber-100">{t("todayHoliday")}: {d.todayHolidayName}</Text>
            </View>
          )}
          <View className="flex-row gap-3">
            <Stat value={d.sections.length} label={t("myClasses")} />
            <Stat value={d.totalStudents} label={t("students")} />
            <Stat value={d.periodsPerWeek} label={t("periods")} />
          </View>
          {!d.todayIsHoliday && d.attendanceToday.length > 0 && (
            <Card title={t("attendanceToday")} action={d.leaveRequestsToReview > 0 ? <Badge tone="amber">{d.leaveRequestsToReview} {t("pendingReview")}</Badge> : undefined}>
              {d.attendanceToday.map((s, i) => (
                <View key={s.sectionId}>
                  {i > 0 && <Divider />}
                  <Row title={`${s.className} ${s.sectionName}`}
                    subtitle={s.marked ? `${t("att_Present")} ${s.present} · ${t("att_Absent")} ${s.absent} · ${t("att_Leave")} ${s.onLeave}` : `${s.strength} ${t("students")}`}
                    right={<Badge tone={s.marked ? "green" : "amber"}>{s.marked ? t("marked") : t("markAttendance")}</Badge>}
                    onPress={() => router.push({ pathname: "/register/[id]", params: { id: s.sectionId, title: `${s.className} ${s.sectionName}`, period: "0" } })} />
                </View>
              ))}
            </Card>
          )}
          {!d.todayIsHoliday && <TodayTimetableCard />}
          <CommunicationCard />
          <LibraryCard />
          <Card title={t("myClasses")}>
            {d.sections.length === 0 ? <Muted>{t("noClasses")}</Muted> : d.sections.map((s, i) => (
              <View key={s.sectionId}>
                {i > 0 && <Divider />}
                <Row title={`${s.className} ${s.sectionName}`} subtitle={`${s.subjects.join(", ") || "—"} · ${s.studentCount} ${t("students")}`}
                  right={s.isClassTeacher ? <Badge tone="teal">{t("classTeacherBadge")}</Badge> : undefined} onPress={() => openRoster(s)} />
              </View>
            ))}
          </Card>
          <Pressable onPress={() => router.push("/teacher/homework")} accessibilityRole="button">
            <Card title={t("homework")} action={d.submissionsToEvaluate > 0 ? <Badge tone="amber">{d.submissionsToEvaluate} {t("toCheck")}</Badge> : undefined}>
              <Muted>{d.homeworkDueThisWeek} {t("dueThisWeek")}</Muted>
            </Card>
          </Pressable>
          <MarksHomeCard count={d.marksSheetsToComplete} />
          <Card title={t("upcoming")} action={
            <Pressable onPress={() => router.push("/calendar")} accessibilityRole="link" className="flex-row items-center gap-1">
              <CalendarDays size={16} color={colors.primary} /><Text className="text-sm text-primary-700 dark:text-primary-100">{t("seeAll")}</Text>
            </Pressable>}>
            <UpcomingList entries={d.upcoming.slice(0, 5)} />
          </Card>
        </>
      )}
    </Screen>
  );
}

export function TeacherClasses() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const q = useTeacherDashboard();
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : q.data.sections.length === 0 ? (
        <Empty title={t("noClasses")} />
      ) : q.data.sections.map((s) => (
        <Pressable key={s.sectionId} onPress={() => openRoster(s)} accessibilityRole="button">
          <Card>
            <View className="flex-row items-center gap-3">
              <View className="h-12 w-12 items-center justify-center rounded-xl bg-primary-50 dark:bg-primary-700/30"><Users size={22} color={colors.primary} /></View>
              <View className="flex-1">
                <Text className="text-lg font-semibold text-ink dark:text-white">{s.className} {s.sectionName}</Text>
                <Muted>{s.subjects.join(", ") || "—"}</Muted>
              </View>
              <View className="items-end gap-1">
                <Text className="text-lg font-bold text-ink dark:text-white">{s.studentCount}</Text>
                <Muted className="text-xs">{t("students")}</Muted>
              </View>
            </View>
            {s.isClassTeacher && <View className="mt-3"><Badge tone="teal">{t("classTeacherBadge")}</Badge></View>}
          </Card>
        </Pressable>
      ))}
    </Screen>
  );
}
