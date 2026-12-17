import { useQuery } from "@tanstack/react-query";
import { router, Stack, useLocalSearchParams } from "expo-router";
import { CalendarClock, ChevronLeft, ChevronRight } from "lucide-react-native";
import { useState } from "react";
import { Pressable, ScrollView, Text, View } from "react-native";
import { Badge, Card, Divider, ErrorView, Loading, Muted, Screen } from "@/components/ui";
import { api } from "@/lib/api";
import { useFormat, useI18n } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import type { TodayView, WeekCell, WeekView } from "@/lib/types";

const hm = (t?: string | null) => (t ? t.slice(0, 5) : "");
const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
const addDays = (s: string, n: number) => { const d = new Date(`${s}T00:00:00`); d.setDate(d.getDate() + n); return iso(d); };

/** One period row: time, subject (or class, for a teacher), teacher/room, and any cover. */
function PeriodRow({ c, teacherView, highlight }: { c: WeekCell; teacherView: boolean; highlight?: "now" | "next" }) {
  const { t } = useI18n();
  const free = !c.subjectId;
  const main = free ? t("freePeriod") : teacherView ? c.section : c.subject;
  const sub = free ? "" : teacherView ? c.subject : c.substitute ? `${t("cover")}: ${c.substitute.teacherName}` : c.teacher;
  return (
    <View className={`flex-row items-center gap-3 rounded-xl px-2 py-2.5 ${highlight === "now" ? "bg-primary-50 dark:bg-primary-700/20" : ""} ${c.isCover ? "bg-amber-50 dark:bg-amber-900/30" : ""}`}>
      <View className="w-14 items-center">
        <Text className="text-xs font-semibold text-ink dark:text-slate-100">P{c.period}</Text>
        <Text className="text-[11px] text-slate-500">{hm(c.start)}</Text>
      </View>
      <View className="flex-1">
        <Text className={`text-base ${free ? "text-slate-400" : "font-medium text-ink dark:text-slate-100"} ${c.isCoveredByOther ? "line-through" : ""}`}>{main}</Text>
        {!!sub && <Text className={`text-xs ${c.substitute && !teacherView ? "text-amber-700 dark:text-amber-300" : "text-slate-500"}`}>{sub}{c.room ? ` · ${c.room}` : ""}</Text>}
        {c.isCover && <Text className="text-xs font-medium text-amber-700 dark:text-amber-300">{t("coverFor")} {c.substitute?.originalTeacherName}</Text>}
        {c.isCoveredByOther && <Text className="text-xs text-slate-500">{t("coveredBy")} {c.substitute?.teacherName}</Text>}
      </View>
      {highlight && <Badge tone={highlight === "now" ? "blue" : "slate"}>{highlight === "now" ? t("nowLabel") : t("nextLabel")}</Badge>}
    </View>
  );
}

/** Home card: today's periods with the current and next one marked. studentId for a student/child; none for the signed-in teacher. */
export function TodayTimetableCard({ studentId }: { studentId?: string }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  const q = useQuery({ queryKey: ["tt-today", studentId ?? "me"], queryFn: () => api.get<TodayView>(`/timetable/today${studentId ? `?studentId=${studentId}` : ""}`), refetchInterval: 5 * 60_000 });
  const d = q.data;
  if (q.isError || !d) return null;
  const teacherView = !studentId;
  const cells = teacherView ? d.periods : d.periods;
  const open = () => router.push({ pathname: "/timetable", params: studentId ? { studentId } : {} });
  return (
    <Pressable onPress={open} accessibilityRole="button">
      <Card title={teacherView ? t("todaysClasses") : t("todaysTimetable")} action={<CalendarClock size={18} color={colors.muted} />}>
        {d.kind !== "working" ? <Muted>{d.kind === "holiday" ? `${t("holiday")}: ${d.holiday}` : d.kind === "no-timetable" ? t("noTimetable") : t("noSchoolToday")}</Muted>
          : cells.filter((c) => c.subjectId).length === 0 ? <Muted>{t("noClassesToday")}</Muted>
          : cells.filter((c) => c.subjectId || !teacherView).map((c, i) => (
              <View key={`${c.period}-${i}`}>
                {i > 0 && <Divider />}
                <PeriodRow c={c} teacherView={teacherView} highlight={c.period === d.currentPeriod ? "now" : c.period === d.nextPeriod ? "next" : undefined} />
              </View>
            ))}
      </Card>
    </Pressable>
  );
}

/** Weekly timetable with day tabs. Parents pass the child's studentId; teachers see their own week including cover. */
export function TimetableScreen() {
  const { t } = useI18n();
  const f = useFormat();
  const { colors } = useTheme();
  const { studentId } = useLocalSearchParams<{ studentId?: string }>();
  const [date, setDate] = useState<string>();
  const q = useQuery({
    queryKey: ["tt-week", studentId ?? "me", date],
    queryFn: () => api.get<WeekView>(studentId ? `/timetable/students/${studentId}/week${date ? `?date=${date}` : ""}` : `/timetable/my/week${date ? `?date=${date}` : ""}`),
  });
  const w = q.data;
  const days = w?.days.filter((d) => d.kind !== "weekend") ?? [];
  const [pick, setPick] = useState<string>();
  const selected = days.find((d) => d.date === pick) ?? days.find((d) => d.date === w?.today) ?? days[0];
  const teacherView = !studentId;
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("timetable") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !w ? <Loading /> : (
        <>
          <View className="flex-row items-center justify-between">
            <Pressable accessibilityRole="button" accessibilityLabel={t("previousWeek")} onPress={() => { setDate(addDays(w.weekStart, -7)); setPick(undefined); }} className="p-2"><ChevronLeft size={22} color={colors.primary} /></Pressable>
            <View className="items-center">
              <Text className="text-base font-semibold text-ink dark:text-white">{w.title}</Text>
              <Text className="text-xs text-slate-500">{f.dayMonth(w.weekStart)} – {f.dayMonth(addDays(w.weekStart, 6))}</Text>
            </View>
            <Pressable accessibilityRole="button" accessibilityLabel={t("nextWeek")} onPress={() => { setDate(addDays(w.weekStart, 7)); setPick(undefined); }} className="p-2"><ChevronRight size={22} color={colors.primary} /></Pressable>
          </View>
          <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerClassName="gap-2">
            {days.map((d) => {
              const on = d.date === selected?.date;
              return (
                <Pressable key={d.date} onPress={() => setPick(d.date)} accessibilityRole="tab" accessibilityState={{ selected: on }}
                  className={`min-w-[56px] items-center rounded-xl px-3 py-2 ${on ? "bg-primary-600" : "bg-white dark:bg-slate-900"} ${d.date === w.today && !on ? "border border-primary-400" : ""}`}>
                  <Text className={`text-xs ${on ? "text-white" : "text-slate-500"}`}>{f.weekday(d.date)}</Text>
                  <Text className={`text-base font-semibold ${on ? "text-white" : "text-ink dark:text-slate-100"}`}>{new Date(`${d.date}T00:00:00`).getDate()}</Text>
                </Pressable>
              );
            })}
          </ScrollView>
          {selected && (
            <Card title={`${f.weekday(selected.date)}, ${f.dayMonth(selected.date)}`} action={selected.isShort && selected.kind === "working" ? <Badge tone="amber">{t("shortDay")}</Badge> : undefined}>
              {selected.kind !== "working" ? <Muted>{selected.kind === "holiday" ? `${t("holiday")}: ${selected.holiday}` : selected.kind === "no-timetable" ? t("noTimetable") : t("noSchoolToday")}</Muted>
                : (() => {
                    const rows = teacherView ? selected.periods : selected.periods;
                    const slots = selected.slots;
                    // Show breaks between periods, in time order.
                    const items: ({ kind: "p"; c: WeekCell } | { kind: "b"; label: string; start: string; end: string })[] = [];
                    let n = 0;
                    for (const s of slots) {
                      if (s.isBreak) { items.push({ kind: "b", label: s.label, start: s.start, end: s.end }); continue; }
                      n++;
                      const here = rows.filter((c) => c.period === n);
                      if (here.length === 0) items.push({ kind: "p", c: { period: n, label: s.label, start: s.start, end: s.end, isCover: false, isCoveredByOther: false } });
                      here.forEach((c) => items.push({ kind: "p", c }));
                    }
                    return items.map((it, i) => it.kind === "b"
                      ? <View key={`b${i}`} className="my-1 rounded-lg bg-slate-50 px-3 py-1.5 dark:bg-slate-800/60"><Text className="text-xs text-slate-500">{it.label} · {hm(it.start)}–{hm(it.end)}</Text></View>
                      : <PeriodRow key={`p${i}`} c={it.c} teacherView={teacherView} />);
                  })()}
            </Card>
          )}
          {!w.hasTimetable && <Muted>{t("noTimetable")}</Muted>}
        </>
      )}
    </Screen>
  );
}
