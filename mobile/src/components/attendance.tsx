import { ChevronLeft, ChevronRight } from "lucide-react-native";
import { Pressable, Text, View } from "react-native";
import { useFormat, useI18n } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import type { AttendanceStatus, DayMark, LeaveStatus } from "@/lib/types";

export const CYCLE: AttendanceStatus[] = ["Present", "Absent", "Late", "HalfDay", "Leave"];

/** Fill + text classes per status (works in light and dark). */
export const TONE: Record<AttendanceStatus, { bg: string; text: string; dot: string }> = {
  Present: { bg: "bg-emerald-600", text: "text-white", dot: "bg-emerald-500" },
  Absent: { bg: "bg-red-600", text: "text-white", dot: "bg-red-500" },
  Late: { bg: "bg-amber-500", text: "text-white", dot: "bg-amber-500" },
  HalfDay: { bg: "bg-orange-500", text: "text-white", dot: "bg-orange-500" },
  Leave: { bg: "bg-sky-600", text: "text-white", dot: "bg-sky-500" },
  Holiday: { bg: "bg-slate-400", text: "text-white", dot: "bg-slate-400" },
};

export function StatusPill({ status }: { status?: AttendanceStatus | null }) {
  const { t } = useI18n();
  if (!status) return <Text className="text-sm text-slate-400">{t("notMarkedYet")}</Text>;
  return (
    <View className={`self-start rounded-full px-2.5 py-0.5 ${TONE[status].bg}`}>
      <Text className={`text-xs font-semibold ${TONE[status].text}`}>{t(`att_${status}`)}</Text>
    </View>
  );
}

export function LeavePill({ status }: { status: LeaveStatus }) {
  const { t } = useI18n();
  const tone = { Pending: "bg-amber-100 text-amber-800", Approved: "bg-emerald-100 text-emerald-800", Rejected: "bg-red-100 text-red-800", Cancelled: "bg-slate-100 text-slate-600" }[status];
  const [bg, fg] = tone.split(" ");
  return <View className={`self-start rounded-full px-2.5 py-0.5 ${bg}`}><Text className={`text-xs font-medium ${fg}`}>{t(`leave_${status}`)}</Text></View>;
}

export const pct = (v?: number | null) => (v === null || v === undefined ? "—" : `${Number.isInteger(v) ? v : v.toFixed(1)}%`);

export const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
export const monthBounds = (year: number, month: number) => ({ from: iso(new Date(year, month, 1)), to: iso(new Date(year, month + 1, 0)) });

/** Month grid of marks. With onPick it doubles as a date (range) picker. */
export function MonthCalendar({ days, title, onPrev, onNext, onPick, selected }: {
  days: DayMark[] | { date: string; kind?: DayMark["kind"]; status?: AttendanceStatus }[]; title: string;
  onPrev?: () => void; onNext?: () => void; onPick?: (date: string) => void; selected?: { from?: string; to?: string };
}) {
  const { t, lang } = useI18n();
  const { colors } = useTheme();
  if (days.length === 0) return null;
  const first = new Date(`${days[0].date}T00:00:00`);
  const lead = (first.getDay() + 6) % 7;
  const names = lang === "hi" ? ["सो", "मं", "बु", "गु", "शु", "श", "र"] : ["M", "T", "W", "T", "F", "S", "S"];
  const inRange = (d: string) => !!selected?.from && (selected.to ? d >= selected.from && d <= selected.to : d === selected.from);
  return (
    <View>
      <View className="mb-2 flex-row items-center justify-between">
        {onPrev ? <Pressable onPress={onPrev} accessibilityRole="button" accessibilityLabel="Previous month" hitSlop={10}><ChevronLeft size={22} color={colors.primary} /></Pressable> : <View />}
        <Text className="text-base font-semibold text-ink dark:text-slate-100">{title}</Text>
        {onNext ? <Pressable onPress={onNext} accessibilityRole="button" accessibilityLabel="Next month" hitSlop={10}><ChevronRight size={22} color={colors.primary} /></Pressable> : <View />}
      </View>
      <View className="flex-row">{names.map((n, i) => <Text key={i} className="flex-1 text-center text-[11px] font-medium text-slate-400">{n}</Text>)}</View>
      <View className="mt-1 flex-row flex-wrap">
        {Array.from({ length: lead }, (_, i) => <View key={`l${i}`} style={{ width: `${100 / 7}%` }} />)}
        {days.map((d) => {
          const tone = d.status ? TONE[d.status] : null;
          const off = d.kind === "weekend" || d.kind === "before-session";
          const picked = inRange(d.date);
          const label = d.status ? t(`att_${d.status}`) : d.kind === "holiday" ? t("holiday") : "";
          return (
            <View key={d.date} style={{ width: `${100 / 7}%` }} className="p-0.5">
              <Pressable disabled={!onPick || off || d.kind === "holiday"} onPress={() => onPick?.(d.date)} accessibilityLabel={`${d.date} ${label}`}
                className={`h-11 items-center justify-center rounded-lg ${picked ? "bg-primary-600" : tone ? tone.bg : d.kind === "holiday" ? "bg-slate-200 dark:bg-slate-800" : off ? "" : "bg-slate-50 dark:bg-slate-800/60"}`}>
                <Text className={`text-sm font-semibold ${picked || tone ? "text-white" : off ? "text-slate-300 dark:text-slate-600" : "text-ink dark:text-slate-200"}`}>{Number(d.date.slice(8))}</Text>
                {(tone || d.kind === "holiday") && !picked && <Text className={`text-[9px] ${tone ? "text-white" : "text-slate-500"}`}>{d.status ? t(`attShort_${d.status}`) : t("attShort_Holiday")}</Text>}
              </Pressable>
            </View>
          );
        })}
      </View>
    </View>
  );
}

export function Legend() {
  const { t } = useI18n();
  return (
    <View className="flex-row flex-wrap gap-x-3 gap-y-1">
      {(["Present", "Late", "HalfDay", "Leave", "Absent"] as AttendanceStatus[]).map((s) => (
        <View key={s} className="flex-row items-center gap-1"><View className={`h-2.5 w-2.5 rounded-full ${TONE[s].dot}`} /><Text className="text-xs text-slate-500">{t(`att_${s}`)}</Text></View>
      ))}
    </View>
  );
}

/** "12 Dec – 14 Dec" style range. */
export function useRange() {
  const f = useFormat();
  return (from: string, to: string) => (from === to ? f.date(from) : `${f.dayMonth(from)} – ${f.date(to)}`);
}
