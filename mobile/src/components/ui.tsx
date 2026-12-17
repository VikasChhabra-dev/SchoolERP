import { useQuery } from "@tanstack/react-query";
import { AlertTriangle, ChevronRight, Clock, Inbox } from "lucide-react-native";
import type { ReactNode } from "react";
import {
  ActivityIndicator, Image, Platform, Pressable, RefreshControl, ScrollView, Text, TextInput, View,
  type PressableProps, type TextInputProps,
} from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { API_URL, currentSession, fileSource } from "@/lib/api";
import { useI18n, type TKey } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import type { UpcomingModule } from "@/lib/types";

const cx = (...c: (string | false | null | undefined)[]) => c.filter(Boolean).join(" ");

// ---------------- Layout ----------------

export function Screen({ children, refreshing, onRefresh, padded = true }: { children: ReactNode; refreshing?: boolean; onRefresh?: () => void; padded?: boolean }) {
  const { colors } = useTheme();
  return (
    <ScrollView className="flex-1 bg-canvas dark:bg-slate-950" contentContainerClassName={cx(padded && "p-4", "pb-10 gap-4")}
      refreshControl={onRefresh ? <RefreshControl refreshing={!!refreshing} onRefresh={onRefresh} tintColor={colors.primary} /> : undefined}>
      {children}
    </ScrollView>
  );
}

/** Full-screen container for auth pages (respects the notch). */
export function Page({ children }: { children: ReactNode }) {
  const insets = useSafeAreaInsets();
  return <View className="flex-1 bg-canvas dark:bg-slate-950" style={{ paddingTop: insets.top, paddingBottom: insets.bottom }}>{children}</View>;
}

export function Card({ children, className, title, action }: { children: ReactNode; className?: string; title?: string; action?: ReactNode }) {
  return (
    <View className={cx("rounded-2xl border border-slate-200 bg-white p-4 dark:border-slate-800 dark:bg-slate-900", className)}>
      {(title || action) && (
        <View className="mb-3 flex-row items-center justify-between">
          <Text className="text-base font-semibold text-ink dark:text-slate-100">{title}</Text>
          {action}
        </View>
      )}
      {children}
    </View>
  );
}

export function H1({ children }: { children: ReactNode }) {
  return <Text className="text-2xl font-bold text-ink dark:text-white">{children}</Text>;
}
export function Muted({ children, className }: { children: ReactNode; className?: string }) {
  return <Text className={cx("text-sm text-slate-500 dark:text-slate-400", className)}>{children}</Text>;
}
export function Body({ children, className }: { children: ReactNode; className?: string }) {
  return <Text className={cx("text-base text-ink dark:text-slate-100", className)}>{children}</Text>;
}

// ---------------- Controls ----------------

type BtnProps = PressableProps & { title: string; variant?: "primary" | "secondary" | "ghost" | "danger"; loading?: boolean; icon?: ReactNode };
export function Button({ title, variant = "primary", loading, icon, disabled, className, ...rest }: BtnProps & { className?: string }) {
  return (
    <Pressable accessibilityRole="button" disabled={disabled || loading} {...rest}
      className={cx("h-12 flex-row items-center justify-center gap-2 rounded-xl px-4 active:opacity-80",
        variant === "primary" && "bg-primary-600", variant === "secondary" && "border border-slate-300 bg-white dark:border-slate-700 dark:bg-slate-900",
        variant === "ghost" && "bg-transparent", variant === "danger" && "bg-red-600", (disabled || loading) && "opacity-50", className)}>
      {loading ? <ActivityIndicator color={variant === "primary" || variant === "danger" ? "#fff" : "#2563EB"} /> : icon}
      <Text className={cx("text-base font-semibold", variant === "primary" || variant === "danger" ? "text-white" : "text-primary-700 dark:text-primary-100")}>{title}</Text>
    </Pressable>
  );
}

export function Input({ label, error, hint, className, ...rest }: TextInputProps & { label: string; error?: string; hint?: string }) {
  const { colors } = useTheme();
  return (
    <View className="gap-1.5">
      <Text className="text-sm font-medium text-slate-700 dark:text-slate-300">{label}</Text>
      <TextInput placeholderTextColor={colors.muted} accessibilityLabel={label}
        className={cx("h-12 rounded-xl border bg-white px-4 text-base text-ink dark:bg-slate-900 dark:text-slate-100",
          error ? "border-red-500" : "border-slate-300 dark:border-slate-700", className)} {...rest} />
      {error ? <Text className="text-xs text-red-600">{error}</Text> : hint ? <Text className="text-xs text-slate-500">{hint}</Text> : null}
    </View>
  );
}

export function Badge({ children, tone = "slate" }: { children: ReactNode; tone?: "slate" | "blue" | "teal" | "amber" | "green" }) {
  const tones = {
    slate: "bg-slate-100 dark:bg-slate-800", blue: "bg-primary-50 dark:bg-primary-700/30", teal: "bg-secondary-50 dark:bg-teal-900/40",
    amber: "bg-amber-50 dark:bg-amber-900/40", green: "bg-emerald-50 dark:bg-emerald-900/40",
  };
  const text = {
    slate: "text-slate-700 dark:text-slate-300", blue: "text-primary-700 dark:text-primary-100", teal: "text-secondary-700 dark:text-teal-200",
    amber: "text-amber-800 dark:text-amber-200", green: "text-emerald-700 dark:text-emerald-200",
  };
  return <View className={cx("self-start rounded-full px-2.5 py-0.5", tones[tone])}><Text className={cx("text-xs font-medium", text[tone])}>{children}</Text></View>;
}

export function Row({ title, subtitle, right, onPress, left }: { title: string; subtitle?: string; right?: ReactNode; onPress?: () => void; left?: ReactNode }) {
  const { colors } = useTheme();
  return (
    <Pressable onPress={onPress} disabled={!onPress} accessibilityRole={onPress ? "button" : undefined} className="flex-row items-center gap-3 py-3 active:opacity-70">
      {left}
      <View className="flex-1">
        <Text className="text-base font-medium text-ink dark:text-slate-100">{title}</Text>
        {subtitle ? <Text className="mt-0.5 text-sm text-slate-500 dark:text-slate-400">{subtitle}</Text> : null}
      </View>
      {right}
      {onPress && <ChevronRight size={18} color={colors.muted} />}
    </Pressable>
  );
}

export const Divider = () => <View className="h-px bg-slate-100 dark:bg-slate-800" />;

// ---------------- States ----------------

export function Loading() {
  const { colors } = useTheme();
  return <View className="flex-1 items-center justify-center bg-canvas p-10 dark:bg-slate-950"><ActivityIndicator size="large" color={colors.primary} /></View>;
}

export function Skeleton({ className }: { className?: string }) {
  return <View className={cx("rounded-xl bg-slate-200 dark:bg-slate-800", className)} />;
}

export function ErrorView({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useI18n();
  return (
    <View className="items-center gap-3 rounded-2xl border border-red-200 bg-red-50 p-5 dark:border-red-900 dark:bg-red-950/40">
      <AlertTriangle size={24} color="#DC2626" />
      <Text className="text-center text-sm text-red-800 dark:text-red-200">{error instanceof Error ? error.message : t("error")}</Text>
      {onRetry && <Button title={t("retry")} variant="secondary" onPress={onRetry} />}
    </View>
  );
}

export function Empty({ title, body }: { title: string; body?: string }) {
  const { colors } = useTheme();
  return (
    <View className="items-center gap-2 rounded-2xl border border-dashed border-slate-300 p-6 dark:border-slate-700">
      <Inbox size={28} color={colors.muted} />
      <Text className="text-center text-base font-medium text-ink dark:text-slate-100">{title}</Text>
      {body ? <Text className="text-center text-sm text-slate-500">{body}</Text> : null}
    </View>
  );
}

const soonText: Record<UpcomingModule["key"], TKey> = {
  attendance: "attendanceSoon", homework: "homeworkSoon", exams: "examsSoon", fees: "feesSoon", payments: "paymentsSoon", timetable: "timetableSoon", announcements: "announcementsSoon",
};

/** Honest placeholder for a module that a later phase delivers: no sample data. */
export function ComingSoon({ module, compact }: { module: UpcomingModule; compact?: boolean }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  return (
    <View className={cx("flex-row items-center gap-3 rounded-2xl border border-dashed border-slate-300 bg-white/60 dark:border-slate-700 dark:bg-slate-900/60", compact ? "p-3" : "p-5")}>
      <Clock size={compact ? 18 : 22} color={colors.muted} />
      <View className="flex-1">
        <Text className="text-sm font-medium text-ink dark:text-slate-100">{t(soonText[module.key])}</Text>
        <Text className="text-xs text-slate-500">{t("comingTitle")} {module.phase} · {t("comingBody")}</Text>
      </View>
    </View>
  );
}

// ---------------- Avatar (private photos) ----------------

/** Photos are private files: native passes the bearer header; web fetches a blob (headers aren't possible on <img>). */
export function Avatar({ fileId, name, size = 48 }: { fileId?: string | null; name: string; size?: number }) {
  const initials = name.split(" ").filter(Boolean).slice(0, 2).map((w) => w[0]).join("").toUpperCase();
  const webBlob = useQuery({
    queryKey: ["file-blob", fileId], enabled: Platform.OS === "web" && !!fileId, staleTime: Infinity,
    queryFn: async () => {
      const res = await fetch(`${API_URL}/api/v1/files/${fileId}`, { headers: { Authorization: `Bearer ${currentSession()?.accessToken}` } });
      if (!res.ok) throw new Error("photo");
      return URL.createObjectURL(await res.blob());
    },
  });
  const style = { width: size, height: size, borderRadius: size / 2 };
  if (fileId && Platform.OS !== "web") return <Image source={fileSource(fileId)} style={style} accessibilityIgnoresInvertColors />;
  if (fileId && webBlob.data) return <Image source={{ uri: webBlob.data }} style={style} />;
  return (
    <View style={style} className="items-center justify-center bg-primary-100 dark:bg-primary-700/40">
      <Text style={{ fontSize: size * 0.36 }} className="font-semibold text-primary-700 dark:text-primary-100">{initials}</Text>
    </View>
  );
}

export function Stat({ value, label }: { value: string | number; label: string }) {
  return (
    <View className="flex-1 rounded-2xl border border-slate-200 bg-white p-3 dark:border-slate-800 dark:bg-slate-900">
      <Text className="text-2xl font-bold text-ink dark:text-white">{value}</Text>
      <Text className="text-xs text-slate-500">{label}</Text>
    </View>
  );
}
