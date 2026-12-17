import { MaterialsCard } from "./homework";
import { router, Stack, useLocalSearchParams } from "expo-router";
import { BookOpen } from "lucide-react-native";
import { useState } from "react";
import { Linking, Pressable, Text, TextInput, View } from "react-native";
import QRCode from "react-native-qrcode-svg";
import { Avatar, Badge, Button, Card, ComingSoon, Divider, Empty, ErrorView, Input, Loading, Muted, Row, Screen } from "@/components/ui";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { StudentExamsSection } from "./exams";
import { useFormat, useI18n, type Lang } from "@/lib/i18n";
import { useCalendar, useIdCard, useRoster, useStudent, useStudentDashboard } from "@/lib/queries";
import { useTheme, type ThemePref } from "@/lib/theme";
import type { Role, UpcomingModule } from "@/lib/types";
import { UpcomingList } from "./student-home";

// ---------------- Academics (student / parent) ----------------

export function AcademicsScreen({ studentId, header }: { studentId?: string; header?: React.ReactNode }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  const q = useStudentDashboard(studentId);
  const cal = useCalendar(200);
  const d = q.data;
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => { void q.refetch(); void cal.refetch(); }}>
      {header}
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !d ? <Loading /> : (
        <>
          <Card title={`${t("subjects")} · ${d.className ?? ""} ${d.sectionName ?? ""}`}>
            {d.subjects.length === 0 ? <Muted>—</Muted> : d.subjects.map((s, i) => (
              <View key={s.subjectId}>
                {i > 0 && <Divider />}
                <Row left={<View className="h-9 w-9 items-center justify-center rounded-lg bg-primary-50 dark:bg-primary-700/30"><BookOpen size={18} color={colors.primary} /></View>}
                  title={s.subjectName} subtitle={`${s.teacherName ?? t("notAssigned")} · ${s.periodsPerWeek} ${t("periodsWeek")}`} />
              </View>
            ))}
          </Card>
          <MaterialsCard />
          <StudentExamsSection studentId={studentId} />
          <Card title={t("calendar")}>
            {cal.data ? <UpcomingList entries={cal.data.entries} /> : <Muted>{t("loading")}</Muted>}
          </Card>
        </>
      )}
    </Screen>
  );
}

// ---------------- Module tabs not built yet ----------------

export function UpcomingModuleScreen({ module, header }: { module: UpcomingModule; header?: React.ReactNode }) {
  return (
    <Screen>
      {header}
      <ComingSoon module={module} />
    </Screen>
  );
}

// ---------------- Calendar ----------------

export function CalendarScreen() {
  const { t } = useI18n();
  const { studentId } = useLocalSearchParams<{ studentId?: string }>();
  const q = useCalendar(200, studentId);
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("calendar") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : (
        <Card><UpcomingList entries={q.data.entries} /></Card>
      )}
    </Screen>
  );
}

// ---------------- Digital ID card ----------------

export function IdCardScreen() {
  const { t } = useI18n();
  const f = useFormat();
  const { studentId } = useLocalSearchParams<{ studentId: string }>();
  const q = useIdCard(studentId);
  const c = q.data;
  return (
    <Screen>
      <Stack.Screen options={{ title: t("idCard") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !c ? <Loading /> : (
        <View className="overflow-hidden rounded-3xl bg-white shadow-lg" style={{ elevation: 4 }}>
          <View className="bg-primary-600 px-5 py-4">
            <Text className="text-lg font-bold text-white">{c.schoolName}</Text>
            <Text className="text-xs text-primary-100">{c.schoolAddress}</Text>
          </View>
          <View className="items-center gap-3 p-5">
            <Avatar fileId={c.photoFileId} name={c.studentName} size={96} />
            <Text className="text-xl font-bold text-ink">{c.studentName}</Text>
            <Badge tone="blue">{`${c.className ?? ""} ${c.sectionName ?? ""}${c.rollNumber ? ` · ${t("roll")} ${c.rollNumber}` : ""}`}</Badge>
            <View className="w-full gap-1.5 rounded-2xl bg-slate-50 p-4">
              {([[t("admissionNo"), c.admissionNumber], [t("dob"), f.date(c.dateOfBirth)], [t("bloodGroup"), c.bloodGroup ?? "—"], [t("parent"), c.parentName ?? "—"], ["", c.parentMobile ?? ""]] as const)
                .filter(([, v]) => v).map(([k, v], i) => (
                  <View key={i} className="flex-row justify-between"><Text className="text-sm text-slate-500">{k}</Text><Text className="text-sm font-medium text-ink">{v}</Text></View>
                ))}
            </View>
            <QRCode value={c.qrPayload} size={150} />
            <Text className="text-xs text-slate-500">{t("scanToVerify")}</Text>
          </View>
          <View className="bg-secondary-600 px-5 py-2"><Text className="text-center text-xs text-white">{t("session")} {c.sessionName}{c.validTill ? ` · ${t("validTill")} ${f.date(c.validTill)}` : ""}</Text></View>
        </View>
      )}
    </Screen>
  );
}

// ---------------- Teacher: class list & student ----------------

export function RosterScreen() {
  const { t } = useI18n();
  const { id, title } = useLocalSearchParams<{ id: string; title?: string }>();
  const q = useRoster(id);
  const [search, setSearch] = useState("");
  const { colors } = useTheme();
  const rows = (q.data?.items ?? []).filter((s) => !search || `${s.fullName} ${s.admissionNumber}`.toLowerCase().includes(search.toLowerCase()));
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: title ?? t("roster") }} />
      <TextInput value={search} onChangeText={setSearch} placeholder={t("search")} placeholderTextColor={colors.muted} accessibilityLabel={t("search")}
        className="h-11 rounded-xl border border-slate-300 bg-white px-4 text-base text-ink dark:border-slate-700 dark:bg-slate-900 dark:text-slate-100" />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : (
        <Card>
          <Muted className="mb-1">{q.data.totalCount} {t("students")}</Muted>
          {rows.map((s, i) => (
            <View key={s.id}>
              {i > 0 && <Divider />}
              <Row left={<Avatar fileId={s.photoFileId} name={s.fullName} size={40} />} title={`${s.rollNumber ? `${s.rollNumber}. ` : ""}${s.fullName}`}
                subtitle={s.admissionNumber} onPress={() => router.push({ pathname: "/pupil/[id]", params: { id: s.id } })} />
            </View>
          ))}
        </Card>
      )}
    </Screen>
  );
}

export function PupilScreen() {
  const { t } = useI18n();
  const f = useFormat();
  const { id } = useLocalSearchParams<{ id: string }>();
  const q = useStudent(id);
  const s = q.data;
  return (
    <Screen>
      <Stack.Screen options={{ title: s?.fullName ?? "" }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !s ? <Loading /> : (
        <>
          <Card>
            <View className="flex-row items-center gap-4">
              <Avatar fileId={s.photoFileId} name={s.fullName} size={64} />
              <View className="flex-1">
                <Text className="text-lg font-bold text-ink dark:text-white">{s.fullName}</Text>
                <Muted>{s.current ? `${s.current.className} ${s.current.sectionName}${s.current.rollNumber ? ` · ${t("roll")} ${s.current.rollNumber}` : ""}` : "—"}</Muted>
                <Muted>{t("admissionNo")} {s.admissionNumber}</Muted>
              </View>
            </View>
            <View className="mt-4 gap-1.5">
              <View className="flex-row justify-between"><Muted>{t("dob")}</Muted><Text className="text-sm text-ink dark:text-slate-100">{f.date(s.dateOfBirth)}</Text></View>
              <View className="flex-row justify-between"><Muted>{t("bloodGroup")}</Muted><Text className="text-sm text-ink dark:text-slate-100">{s.bloodGroup ?? "—"}</Text></View>
            </View>
          </Card>
          <Card title={t("parent")}>
            {s.parents.length === 0 ? <Muted>—</Muted> : s.parents.map((p, i) => (
              <View key={p.parentId}>
                {i > 0 && <Divider />}
                <Row title={p.fullName} subtitle={`${p.relationship} · ${p.mobile}`}
                  right={<Pressable accessibilityRole="button" accessibilityLabel={`${t("call")} ${p.fullName}`} onPress={() => void Linking.openURL(`tel:${p.mobile}`)}
                    className="rounded-lg bg-secondary-50 px-3 py-1.5 dark:bg-teal-900/40"><Text className="text-sm font-medium text-secondary-700 dark:text-teal-200">{t("call")}</Text></Pressable>} />
              </View>
            ))}
          </Card>
        </>
      )}
    </Screen>
  );
}

// ---------------- Profile (all roles) ----------------

function Segmented<T extends string>({ value, options, onChange }: { value: T; options: { value: T; label: string }[]; onChange: (v: T) => void }) {
  return (
    <View className="flex-row rounded-xl bg-slate-100 p-1 dark:bg-slate-800">
      {options.map((o) => (
        <Pressable key={o.value} onPress={() => onChange(o.value)} accessibilityRole="button" accessibilityState={{ selected: value === o.value }}
          className={`flex-1 items-center rounded-lg py-2 ${value === o.value ? "bg-white dark:bg-slate-950" : ""}`}>
          <Text className={`text-sm ${value === o.value ? "font-semibold text-ink dark:text-white" : "text-slate-500"}`}>{o.label}</Text>
        </Pressable>
      ))}
    </View>
  );
}

export function ProfileScreen({ extra }: { extra?: React.ReactNode }) {
  const { t, lang, setLang } = useI18n();
  const { pref, setPref } = useTheme();
  const { user, roles, activeRole, setActiveRole, signOut, refreshUser } = useAuth();
  const [busy, setBusy] = useState(false);

  const changeLang = async (l: Lang) => {
    setLang(l);
    try { await api.put("/me/preferences", { language: l }); await refreshUser(); } catch { /* local choice still applies */ }
  };

  if (!user) return null;
  return (
    <Screen>
      <Card>
        <View className="flex-row items-center gap-4">
          <Avatar name={user.fullName} size={56} />
          <View className="flex-1">
            <Text className="text-lg font-bold text-ink dark:text-white">{user.fullName}</Text>
            <Muted>{[user.mobile, user.email].filter(Boolean).join(" · ")}</Muted>
            <Muted>{t("school")}: {user.schoolName}</Muted>
          </View>
        </View>
      </Card>
      {extra}
      {roles.length > 1 && (
        <Card title={t("switchRole")}>
          <Segmented<Role> value={activeRole ?? roles[0]} options={roles.map((r) => ({ value: r, label: t(`role_${r}`) }))}
            onChange={(r) => { setActiveRole(r); router.replace("/"); }} />
        </Card>
      )}
      <Card title={t("language")}>
        <Segmented<Lang> value={lang} options={[{ value: "en", label: "English" }, { value: "hi", label: "हिन्दी" }]} onChange={(l) => void changeLang(l)} />
      </Card>
      <Card title={t("theme")}>
        <Segmented<ThemePref> value={pref} options={[{ value: "system", label: t("system") }, { value: "light", label: t("light") }, { value: "dark", label: t("dark") }]} onChange={setPref} />
      </Card>
      <Card>
        <Row title={t("changePassword")} onPress={() => router.push("/change-password")} />
      </Card>
      <Button title={t("signOut")} variant="secondary" loading={busy} onPress={async () => { setBusy(true); await signOut(); }} />
      <Muted className="text-center">{t("version")} 1.0.0</Muted>
    </Screen>
  );
}

export function ChangePasswordScreen() {
  const { t } = useI18n();
  const { signOut } = useAuth();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);
  const [busy, setBusy] = useState(false);
  const strong = next.length >= 8 && /[A-Za-z]/.test(next) && /\d/.test(next) && next !== current;
  return (
    <Screen>
      <Stack.Screen options={{ title: t("changePassword") }} />
      {done ? (
        <Card><Text className="text-base text-ink dark:text-slate-100">{t("passwordChanged")}</Text><Button className="mt-4" title={t("signIn")} onPress={() => void signOut()} /></Card>
      ) : (
        <Card>
          <View className="gap-4">
            {error && <Text className="text-sm text-red-600">{error}</Text>}
            <Input label={t("currentPassword")} secureTextEntry value={current} onChangeText={setCurrent} />
            <Input label={t("newPassword")} secureTextEntry value={next} onChangeText={setNext} hint={t("passwordRules")} />
            <Button title={t("save")} loading={busy} disabled={!current || !strong} onPress={async () => {
              setError(null); setBusy(true);
              try { await api.post("/auth/password/change", { currentPassword: current, newPassword: next }); setDone(true); }
              catch (e) { setError(e instanceof Error ? e.message : t("error")); } finally { setBusy(false); }
            }} />
          </View>
        </Card>
      )}
    </Screen>
  );
}

export { Empty };
