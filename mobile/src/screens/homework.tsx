import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { router, Stack, useLocalSearchParams } from "expo-router";
import { Camera, Check, ExternalLink, FileText, ImagePlus, Paperclip, Plus, X } from "lucide-react-native";
import { useState } from "react";
import { Image, Linking, Platform, Pressable, Switch, Text, View } from "react-native";
import { MonthCalendar, monthBounds } from "@/components/attendance";
import { Badge, Button, Card, Divider, Empty, ErrorView, Input, Muted, Screen, Skeleton } from "@/components/ui";
import { api, API_URL, ApiError, currentSession, upload } from "@/lib/api";
import { appendFile, openPrivateFile, pickImage, pickPdf, type Picked } from "@/lib/files";
import { useFormat, useI18n } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import type { FileRef, HomeworkDetail, HomeworkListItem, HomeworkTarget, MaterialItem, Paged, SubmissionStatus, SubmissionView } from "@/lib/types";

const errText = (e: unknown) => (e instanceof ApiError || e instanceof Error ? e.message : String(e));

const TONE: Record<SubmissionStatus, string> = {
  Pending: "bg-slate-100 text-slate-700", Submitted: "bg-primary-50 text-primary-700", Late: "bg-amber-100 text-amber-800",
  Evaluated: "bg-emerald-100 text-emerald-800", Returned: "bg-red-100 text-red-800",
};

function StatusTag({ status }: { status: SubmissionStatus }) {
  const { t } = useI18n();
  const [bg, fg] = TONE[status].split(" ");
  return <View className={`self-start rounded-full px-2.5 py-0.5 ${bg}`}><Text className={`text-xs font-medium ${fg}`}>{t(`hwStatus_${status}`)}</Text></View>;
}

function useDue() {
  const { t, locale } = useI18n();
  return (iso: string) => {
    const d = new Date(iso);
    const today = new Date();
    const time = d.toLocaleTimeString(locale, { hour: "numeric", minute: "2-digit" });
    if (d.toDateString() === today.toDateString()) return `${t("dueToday")} · ${time}`;
    return `${t("due")} ${d.toLocaleDateString(locale, { weekday: "short", day: "numeric", month: "short" })} · ${time}`;
  };
}

export function HomeworkCard({ h, studentId }: { h: HomeworkListItem; studentId?: string }) {
  const { t } = useI18n();
  const due = useDue();
  const { colors } = useTheme();
  const toCheck = h.stats ? h.stats.submitted - h.stats.evaluated : 0;
  return (
    <Pressable onPress={() => router.push({ pathname: "/homework/[id]", params: { id: h.id, ...(studentId ? { studentId } : {}) } })} accessibilityRole="button">
      <Card>
        <View className="flex-row items-start justify-between gap-2">
          <View className="flex-1 gap-1">
            <Text className="text-xs font-semibold uppercase tracking-wide text-primary-700 dark:text-primary-100">{h.subjectName}</Text>
            <Text className="text-base font-semibold text-ink dark:text-slate-100">{h.title}</Text>
            <Text className={`text-sm ${h.isOverdue ? "text-red-600" : "text-slate-500"}`}>{due(h.dueAt)}</Text>
            {h.stats && <Muted>{h.sections.map((s) => s.label).join(", ")}</Muted>}
          </View>
          <View className="items-end gap-1">
            {h.mine && (h.requiresSubmission || h.mine.status !== "Pending" ? <StatusTag status={h.mine.status} /> : <Badge>{t("notebookCheck")}</Badge>)}
            {h.mine?.score != null && <Text className="text-sm font-semibold text-ink dark:text-white">{h.mine.score}{h.maxScore ? `/${h.maxScore}` : ""}</Text>}
            {h.stats && h.requiresSubmission && <Text className="text-sm font-semibold text-ink dark:text-white">{h.stats.submitted}/{h.stats.students}</Text>}
            {toCheck > 0 && <Badge tone="amber">{toCheck} {t("toCheck")}</Badge>}
            {h.attachmentCount > 0 && <Paperclip size={14} color={colors.muted} />}
          </View>
        </View>
      </Card>
    </Pressable>
  );
}

// =====================================================================
// Student / parent
// =====================================================================

type Filter = "pending" | "overdue" | "submitted" | "evaluated" | "all";
const FILTERS: [Filter, "hw_todo" | "hw_overdue" | "hw_submitted" | "hw_checked" | "allWork"][] =
  [["pending", "hw_todo"], ["overdue", "hw_overdue"], ["submitted", "hw_submitted"], ["evaluated", "hw_checked"], ["all", "allWork"]];

export function StudentHomeworkScreen({ studentId, header }: { studentId?: string; header?: React.ReactNode }) {
  const { t } = useI18n();
  const [filter, setFilter] = useState<Filter>("pending");
  const q = useQuery({
    queryKey: ["hw-student", studentId ?? "me", filter],
    queryFn: () => api.get<Paged<HomeworkListItem>>(`/homework/student?filter=${filter}&pageSize=50${studentId ? `&studentId=${studentId}` : ""}`),
  });
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      {header}
      <View className="flex-row flex-wrap gap-2">
        {FILTERS.map(([k, label]) => (
          <Pressable key={k} onPress={() => setFilter(k)} accessibilityRole="tab" accessibilityState={{ selected: filter === k }}
            className={`rounded-full border px-3 py-1.5 ${filter === k ? "border-primary-600 bg-primary-600" : "border-slate-300 bg-white dark:border-slate-700 dark:bg-slate-900"}`}>
            <Text className={`text-sm font-medium ${filter === k ? "text-white" : "text-slate-700 dark:text-slate-200"}`}>{t(label)}</Text>
          </Pressable>
        ))}
      </View>
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Skeleton className="h-40" />
        : q.data.items.length === 0 ? <Empty title={t("noHomework")} />
        : q.data.items.map((h) => <HomeworkCard key={h.id} h={h} studentId={studentId} />)}
    </Screen>
  );
}

function FileChips({ files, onRemove }: { files: FileRef[]; onRemove?: (f: FileRef) => void }) {
  const { colors } = useTheme();
  const [err, setErr] = useState<string | null>(null);
  if (files.length === 0) return null;
  return (
    <View className="gap-2">
      {files.map((f) => (
        <View key={f.id} className="flex-row items-center gap-2 rounded-xl border border-slate-200 px-3 py-2 dark:border-slate-700">
          {f.contentType.startsWith("image/") ? <ImagePlus size={16} color={colors.primary} /> : <FileText size={16} color={colors.primary} />}
          <Pressable className="flex-1" onPress={() => openPrivateFile(f).catch((e) => setErr(errText(e)))} accessibilityRole="link">
            <Text numberOfLines={1} className="text-sm text-primary-700 dark:text-primary-100">{f.fileName}</Text>
          </Pressable>
          <Text className="text-xs text-slate-400">{Math.ceil(f.sizeBytes / 1024)} KB</Text>
          {onRemove && <Pressable onPress={() => onRemove(f)} accessibilityLabel={`Remove ${f.fileName}`} hitSlop={8}><X size={16} color="#DC2626" /></Pressable>}
        </View>
      ))}
      {err && <Text className="text-xs text-red-600">{err}</Text>}
    </View>
  );
}

/** Image from private storage (bearer token). */
function PrivateImage({ file }: { file: FileRef }) {
  const blob = useQuery({
    queryKey: ["file-blob", file.id], enabled: Platform.OS === "web", staleTime: Infinity,
    queryFn: async () => URL.createObjectURL(await (await fetch(`${API_URL}/api/v1/files/${file.id}`, { headers: { Authorization: `Bearer ${currentSession()?.accessToken}` } })).blob()),
  });
  const source = Platform.OS === "web" ? (blob.data ? { uri: blob.data } : null)
    : { uri: `${API_URL}/api/v1/files/${file.id}`, headers: { Authorization: `Bearer ${currentSession()?.accessToken ?? ""}` } };
  if (!source) return <Skeleton className="h-48" />;
  return <Image source={source} style={{ width: "100%", height: 220, borderRadius: 12 }} resizeMode="contain" accessibilityLabel={file.fileName} />;
}

function HomeworkInfo({ h }: { h: HomeworkDetail }) {
  const { t } = useI18n();
  const due = useDue();
  return (
    <>
      <View className="gap-1">
        <Text className="text-xs font-semibold uppercase tracking-wide text-primary-700 dark:text-primary-100">{h.subjectName} · {h.teacherName}</Text>
        <Text className="text-xl font-bold text-ink dark:text-white">{h.title}</Text>
        <Text className={`text-sm ${h.isOverdue ? "text-red-600" : "text-slate-500"}`}>{due(h.dueAt)}{h.maxScore ? ` · ${t("marks")} ${h.maxScore}` : ""}</Text>
      </View>
      <Card title={t("instructions")}>
        <Text className="text-base leading-6 text-ink dark:text-slate-100">{h.description}</Text>
        {h.attachments.length > 0 && <View className="mt-3"><FileChips files={h.attachments} /></View>}
      </Card>
    </>
  );
}

export function HomeworkDetailScreen() {
  const { id, studentId } = useLocalSearchParams<{ id: string; studentId?: string }>();
  const { t } = useI18n();
  const q = useQuery({ queryKey: ["hw-detail", id, studentId ?? "me"], queryFn: () => api.get<HomeworkDetail>(`/homework/${id}${studentId ? `?studentId=${studentId}` : ""}`) });
  return (
    <>
      <Stack.Screen options={{ title: t("homeworkTitle") }} />
      {q.isError ? <Screen><ErrorView error={q.error} onRetry={() => void q.refetch()} /></Screen>
        : !q.data ? <Screen><Skeleton className="h-60" /></Screen>
        : q.data.stats ? <TeacherDetail h={q.data} /> : <StudentDetail h={q.data} studentId={studentId} />}
    </>
  );
}

function StudentDetail({ h, studentId }: { h: HomeworkDetail; studentId?: string }) {
  const { t } = useI18n();
  const f = useFormat();
  const qc = useQueryClient();
  const mine = h.mine;
  const sid = studentId ?? mine?.studentId;
  const [text, setText] = useState(mine?.content ?? "");
  const refresh = async () => { await qc.invalidateQueries({ queryKey: ["hw-detail", h.id] }); await qc.invalidateQueries({ queryKey: ["hw-student"] }); await qc.invalidateQueries({ queryKey: ["student-dashboard"] }); };
  const addFile = useMutation({
    mutationFn: async (p: Picked) => { const form = new FormData(); form.append("studentId", sid!); appendFile(form, "file", p); return upload<SubmissionView>(`/homework/${h.id}/submission/files`, form); },
    onSuccess: refresh,
  });
  const removeFile = useMutation({ mutationFn: (fileId: string) => api.del(`/homework/${h.id}/submission/files/${fileId}?studentId=${sid}`), onSuccess: refresh });
  const submit = useMutation({ mutationFn: () => api.post<SubmissionView>(`/homework/${h.id}/submission`, { studentId: sid, content: text || null }), onSuccess: refresh });
  const pick = async (kind: "photo" | "camera" | "pdf") => {
    const p = kind === "pdf" ? await pickPdf() : await pickImage(kind === "camera");
    if (p) addFile.mutate(p);
  };
  const busy = addFile.isPending || removeFile.isPending;
  const error = addFile.error ?? removeFile.error ?? submit.error;

  return (
    <Screen>
      <HomeworkInfo h={h} />
      {!h.requiresSubmission ? (
        <Card><Text className="text-base text-ink dark:text-slate-100">{t("doneInNotebook")}</Text>
          {mine && mine.status !== "Pending" && <View className="mt-2 flex-row items-center gap-2"><StatusTag status={mine.status} />{mine.feedback && <Muted>{mine.feedback}</Muted>}</View>}
        </Card>
      ) : mine && (
        <Card title={t("yourWork")} action={<StatusTag status={mine.status} />}>
          {mine.submittedAt && <Muted>{t("submittedAt")} {f.date(mine.submittedAt)}{mine.isLate ? ` · ${t("hwStatus_Late")}` : ""}{mine.submittedByName ? ` · ${t("by")} ${mine.submittedByName}` : ""}</Muted>}
          {(mine.feedback || mine.score != null) && (
            <View className={`mt-3 gap-1 rounded-xl p-3 ${mine.status === "Returned" ? "bg-red-50 dark:bg-red-950/40" : "bg-emerald-50 dark:bg-emerald-900/30"}`}>
              {mine.score != null && <Text className="text-lg font-bold text-ink dark:text-white">{t("marks")}: {mine.score}{h.maxScore ? ` / ${h.maxScore}` : ""}</Text>}
              {mine.feedback && <Text className="text-sm text-ink dark:text-slate-100">{t("teacherNote")}: {mine.feedback}</Text>}
              {mine.evaluatedBy && <Muted>— {mine.evaluatedBy}</Muted>}
            </View>
          )}
          {mine.canEdit ? (
            <View className="mt-3 gap-3">
              <Input label={t("writeAnswer")} value={text} onChangeText={setText} multiline className="h-28 py-3" maxLength={8000} />
              <FileChips files={mine.files} onRemove={(x) => removeFile.mutate(x.id)} />
              <View className="flex-row gap-2">
                <Button className="flex-1" variant="secondary" title={t("addPhoto")} icon={<ImagePlus size={18} color="#2563EB" />} disabled={busy || mine.files.length >= 5} onPress={() => void pick("photo")} />
                {Platform.OS !== "web" && <Button className="flex-1" variant="secondary" title={t("takePhoto")} icon={<Camera size={18} color="#2563EB" />} disabled={busy || mine.files.length >= 5} onPress={() => void pick("camera")} />}
                <Button className="flex-1" variant="secondary" title={t("addPdf")} icon={<FileText size={18} color="#2563EB" />} disabled={busy || mine.files.length >= 5} onPress={() => void pick("pdf")} />
              </View>
              <Muted>{h.allowLateSubmission ? t("lateAllowed") : t("noLate")}</Muted>
              {error && <Text className="text-sm text-red-600">{errText(error)}</Text>}
              <Button title={mine.status === "Pending" ? t("submitWork") : t("resubmit")} loading={submit.isPending} disabled={busy || (!text.trim() && mine.files.length === 0)} onPress={() => submit.mutate()} />
            </View>
          ) : (
            <View className="mt-3 gap-3">
              {mine.content ? <Text className="text-base text-ink dark:text-slate-100">{mine.content}</Text> : null}
              <FileChips files={mine.files} />
              {mine.status === "Pending" && h.isOverdue && !h.allowLateSubmission && <Muted>{t("noLate")}</Muted>}
            </View>
          )}
        </Card>
      )}
    </Screen>
  );
}

// =====================================================================
// Teacher
// =====================================================================

export function TeacherHomeworkScreen() {
  const { t } = useI18n();
  const q = useQuery({ queryKey: ["hw-teacher"], queryFn: () => api.get<Paged<HomeworkListItem>>("/homework?mine=true&pageSize=50") });
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Button title={t("setHomework")} icon={<Plus size={18} color="#fff" />} onPress={() => router.push("/homework/new")} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Skeleton className="h-40" />
        : q.data.items.length === 0 ? <Empty title={t("noHomework")} />
        : q.data.items.map((h) => <HomeworkCard key={h.id} h={h} />)}
    </Screen>
  );
}

function TeacherDetail({ h }: { h: HomeworkDetail }) {
  const { t } = useI18n();
  const [section, setSection] = useState(h.sections[0]?.sectionId);
  const q = useQuery({ queryKey: ["hw-subs", h.id, section], queryFn: () => api.get<SubmissionView[]>(`/homework/${h.id}/submissions?sectionId=${section}`) });
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <HomeworkInfo h={h} />
      {h.stats && (
        <View className="flex-row gap-3">
          {[[h.stats.submitted, t("hw_submitted")], [h.stats.evaluated, t("hw_checked")], [h.stats.pending, t("hw_todo")]].map(([v, l]) => (
            <View key={l as string} className="flex-1 rounded-2xl border border-slate-200 bg-white p-3 dark:border-slate-800 dark:bg-slate-900">
              <Text className="text-2xl font-bold text-ink dark:text-white">{v}</Text><Text className="text-xs text-slate-500">{l}</Text>
            </View>))}
        </View>
      )}
      {h.sections.length > 1 && (
        <View className="flex-row gap-2">
          {h.sections.map((s) => (
            <Pressable key={s.sectionId} onPress={() => setSection(s.sectionId)} accessibilityRole="tab" accessibilityState={{ selected: section === s.sectionId }}
              className={`rounded-full border px-3 py-1.5 ${section === s.sectionId ? "border-primary-600 bg-primary-600" : "border-slate-300 dark:border-slate-700"}`}>
              <Text className={section === s.sectionId ? "font-medium text-white" : "text-ink dark:text-slate-100"}>{s.label}</Text>
            </Pressable>
          ))}
        </View>
      )}
      {q.isError ? <ErrorView error={q.error} /> : !q.data ? <Skeleton className="h-60" /> : !h.requiresSubmission
        ? <NotebookCheck key={section} h={h} section={section!} rows={q.data} />
        : (
          <Card className="p-0">
            {q.data.map((s, i) => (
              <View key={s.studentId}>
                {i > 0 && <Divider />}
                <Pressable disabled={!h.canEvaluate} onPress={() => router.push({ pathname: "/homework/review", params: { id: h.id, studentId: s.studentId, section: section! } })}
                  accessibilityRole="button" className="flex-row items-center gap-3 px-4 py-3 active:opacity-70">
                  <Text className="w-6 text-sm text-slate-400">{s.rollNumber ?? ""}</Text>
                  <View className="flex-1">
                    <Text className="text-base text-ink dark:text-slate-100">{s.studentName}</Text>
                    {s.files.length > 0 && <Muted>{s.files.length} 📎{s.attempts > 1 ? ` · #${s.attempts}` : ""}</Muted>}
                  </View>
                  {s.score != null && <Text className="text-sm font-semibold text-ink dark:text-white">{s.score}{h.maxScore ? `/${h.maxScore}` : ""}</Text>}
                  <StatusTag status={s.status} />
                </Pressable>
              </View>
            ))}
          </Card>
        )}
    </Screen>
  );
}

function NotebookCheck({ h, section, rows }: { h: HomeworkDetail; section: string; rows: SubmissionView[] }) {
  const { t } = useI18n();
  const qc = useQueryClient();
  const checked = rows.some((r) => r.status !== "Pending");
  const [done, setDone] = useState<string[]>(() => checked ? rows.filter((r) => r.status === "Evaluated").map((r) => r.studentId) : rows.map((r) => r.studentId));
  const save = useMutation({
    mutationFn: () => api.post<SubmissionView[]>(`/homework/${h.id}/notebook-check`, { sectionId: section, doneStudentIds: done, remark: null }),
    onSuccess: (data) => qc.setQueryData(["hw-subs", h.id, section], data),
  });
  return (
    <Card title={t("notebookCheck")}>
      <Muted>{t("whoDidIt")} · {done.length}/{rows.length}</Muted>
      <View className="mt-2">
        {rows.map((r) => {
          const on = done.includes(r.studentId);
          return (
            <Pressable key={r.studentId} onPress={() => setDone((d) => on ? d.filter((x) => x !== r.studentId) : [...d, r.studentId])} accessibilityRole="checkbox"
              accessibilityState={{ checked: on }} className="flex-row items-center gap-3 py-2">
              <View className={`h-6 w-6 items-center justify-center rounded-md border ${on ? "border-emerald-600 bg-emerald-600" : "border-slate-400"}`}>{on && <Check size={16} color="#fff" />}</View>
              <Text className="text-base text-ink dark:text-slate-100">{r.rollNumber}. {r.studentName}</Text>
            </Pressable>
          );
        })}
      </View>
      {save.error && <Text className="text-sm text-red-600">{errText(save.error)}</Text>}
      <Button className="mt-3" title={save.isSuccess ? t("saved") : t("saveCheck")} loading={save.isPending} onPress={() => save.mutate()} />
    </Card>
  );
}

export function ReviewScreen() {
  const { id, studentId, section } = useLocalSearchParams<{ id: string; studentId: string; section: string }>();
  const { t } = useI18n();
  const f = useFormat();
  const qc = useQueryClient();
  const detail = useQuery({ queryKey: ["hw-detail", id, "me"], queryFn: () => api.get<HomeworkDetail>(`/homework/${id}`) });
  const subs = useQuery({ queryKey: ["hw-subs", id, section], queryFn: () => api.get<SubmissionView[]>(`/homework/${id}/submissions?sectionId=${section}`) });
  const s = subs.data?.find((x) => x.studentId === studentId);
  const [score, setScore] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const act = useMutation({
    mutationFn: (action: "Evaluate" | "Return") => api.post(`/homework/${id}/evaluate`, {
      studentId, action, score: action === "Evaluate" && (score ?? s?.score?.toString() ?? "") !== "" ? Number(score ?? s?.score) : null, feedback: (feedback ?? "") || null,
    }),
    onSuccess: async () => { await qc.invalidateQueries({ queryKey: ["hw-subs", id] }); await qc.invalidateQueries({ queryKey: ["hw-detail", id] }); await qc.invalidateQueries({ queryKey: ["hw-teacher"] }); router.back(); },
  });
  const h = detail.data;
  return (
    <Screen>
      <Stack.Screen options={{ title: s?.studentName ?? "" }} />
      {!h || !s ? <Skeleton className="h-60" /> : (
        <>
          <View className="flex-row items-center justify-between"><Text className="text-base font-semibold text-ink dark:text-slate-100">{h.title}</Text><StatusTag status={s.status} /></View>
          <Card>
            {s.submittedAt ? <Muted>{t("submittedAt")} {f.date(s.submittedAt)}{s.isLate ? ` · ${t("hwStatus_Late")}` : ""}{s.submittedByName ? ` · ${t("by")} ${s.submittedByName}` : ""}</Muted> : <Muted>—</Muted>}
            {s.content ? <Text className="mt-2 text-base text-ink dark:text-slate-100">{s.content}</Text> : null}
            <View className="mt-3 gap-3">
              {s.files.filter((x) => x.contentType.startsWith("image/")).map((x) => <PrivateImage key={x.id} file={x} />)}
              <FileChips files={s.files} />
            </View>
          </Card>
          {h.maxScore != null && <Input label={`${t("marks")} (/${h.maxScore})`} keyboardType="decimal-pad" value={score ?? s.score?.toString() ?? ""} onChangeText={setScore} />}
          <Input label={t("feedback")} value={feedback ?? ""} onChangeText={setFeedback} multiline className="h-24 py-3" />
          {act.error && <Text className="text-sm text-red-600">{errText(act.error)}</Text>}
          <Button title={t("markChecked")} loading={act.isPending && act.variables === "Evaluate"} onPress={() => act.mutate("Evaluate")} />
          {(s.status === "Submitted" || s.status === "Late" || s.status === "Evaluated") &&
            <Button variant="danger" title={t("returnRedo")} disabled={!(feedback ?? "").trim()} loading={act.isPending && act.variables === "Return"} onPress={() => act.mutate("Return")} />}
        </>
      )}
    </Screen>
  );
}

export function NewHomeworkScreen() {
  const { t, locale } = useI18n();
  const qc = useQueryClient();
  const targets = useQuery({ queryKey: ["hw-targets"], queryFn: () => api.get<HomeworkTarget[]>("/homework/targets") });
  const [tomorrow] = useState(() => new Date(Date.now() + 86_400_000));
  const [subject, setSubject] = useState<string | null>(null);
  const [sections, setSections] = useState<string[]>([]);
  const [title, setTitle] = useState("");
  const [text, setText] = useState("");
  const [day, setDay] = useState(monthBounds(tomorrow.getFullYear(), tomorrow.getMonth()).from.slice(0, 8) + String(tomorrow.getDate()).padStart(2, "0"));
  const [hour, setHour] = useState(18);
  const [online, setOnline] = useState(true);
  const [late, setLate] = useState(true);
  const [max, setMax] = useState("");
  const [ym, setYm] = useState({ y: tomorrow.getFullYear(), m: tomorrow.getMonth() });
  const all = targets.data ?? [];
  const subjects = [...new Map(all.map((x) => [x.subjectId, x.subjectName])).entries()];
  const sid = subject ?? subjects[0]?.[0];
  const options = all.filter((x) => x.subjectId === sid);
  const create = useMutation({
    mutationFn: () => api.post<HomeworkDetail>("/homework", {
      title, description: text, subjectId: sid, sectionIds: sections, dueAt: new Date(`${day}T${String(hour).padStart(2, "0")}:00:00`).toISOString(),
      requiresSubmission: online, allowLateSubmission: late, maxScore: online && max ? Number(max) : null, teacherId: null,
    }),
    onSuccess: async (h) => { await qc.invalidateQueries({ queryKey: ["hw-teacher"] }); router.replace({ pathname: "/homework/[id]", params: { id: h.id } }); },
  });
  const count = new Date(ym.y, ym.m + 1, 0).getDate();
  const days = Array.from({ length: count }, (_, i) => ({ date: `${monthBounds(ym.y, ym.m).from.slice(0, 8)}${String(i + 1).padStart(2, "0")}`, kind: new Date(ym.y, ym.m, i + 1).getDay() === 0 ? "weekend" as const : undefined }));
  const chip = (on: boolean) => `rounded-full border px-3 py-1.5 ${on ? "border-primary-600 bg-primary-50 dark:bg-primary-700/30" : "border-slate-300 dark:border-slate-700"}`;
  return (
    <Screen>
      <Stack.Screen options={{ title: t("setHomework") }} />
      {targets.isError ? <ErrorView error={targets.error} /> : !targets.data ? <Skeleton className="h-40" /> : all.length === 0 ? <Empty title={t("noClasses")} /> : (
        <>
          <Card title={t("subject")}>
            <View className="flex-row flex-wrap gap-2">{subjects.map(([v, l]) => (
              <Pressable key={v} onPress={() => { setSubject(v); setSections([]); }} accessibilityRole="radio" accessibilityState={{ selected: v === sid }} className={chip(v === sid)}>
                <Text className="text-sm text-ink dark:text-slate-100">{l}</Text></Pressable>))}</View>
            <Text className="mb-2 mt-4 text-sm font-medium text-slate-700 dark:text-slate-300">{t("sections")}</Text>
            <View className="flex-row flex-wrap gap-2">{options.map((o) => {
              const on = sections.includes(o.sectionId);
              return <Pressable key={o.sectionId} onPress={() => setSections((s) => on ? s.filter((x) => x !== o.sectionId) : [...s, o.sectionId])} accessibilityRole="checkbox"
                accessibilityState={{ checked: on }} className={chip(on)}><Text className="text-sm text-ink dark:text-slate-100">{o.sectionLabel}</Text></Pressable>;
            })}</View>
          </Card>
          <Input label={t("title")} value={title} onChangeText={setTitle} maxLength={200} />
          <Input label={t("instructions")} value={text} onChangeText={setText} multiline className="h-28 py-3" maxLength={8000} />
          <Card title={t("dueOn")}>
            <MonthCalendar days={days} title={new Date(ym.y, ym.m, 1).toLocaleDateString(locale, { month: "long", year: "numeric" })}
              onPrev={() => setYm(({ y, m }) => { const d = new Date(y, m - 1, 1); return { y: d.getFullYear(), m: d.getMonth() }; })}
              onNext={() => setYm(({ y, m }) => { const d = new Date(y, m + 1, 1); return { y: d.getFullYear(), m: d.getMonth() }; })}
              onPick={setDay} selected={{ from: day }} />
            <Text className="mb-2 mt-3 text-sm font-medium text-slate-700 dark:text-slate-300">{t("dueTime")}</Text>
            <View className="flex-row flex-wrap gap-2">{[8, 13, 18, 21].map((hh) => (
              <Pressable key={hh} onPress={() => setHour(hh)} accessibilityRole="radio" accessibilityState={{ selected: hour === hh }} className={chip(hour === hh)}>
                <Text className="text-sm text-ink dark:text-slate-100">{new Date(2000, 0, 1, hh).toLocaleTimeString(locale, { hour: "numeric" })}</Text></Pressable>))}</View>
          </Card>
          <Card>
            <View className="flex-row items-center justify-between"><Text className="text-base text-ink dark:text-slate-100">{t("submitOnline")}</Text><Switch value={online} onValueChange={setOnline} /></View>
            {online && <View className="mt-3 flex-row items-center justify-between"><Text className="text-base text-ink dark:text-slate-100">{t("acceptLate")}</Text><Switch value={late} onValueChange={setLate} /></View>}
            {online && <View className="mt-3"><Input label={t("maxMarks")} keyboardType="number-pad" value={max} onChangeText={setMax} /></View>}
            {!online && <Muted className="mt-2">{t("doneInNotebook")}</Muted>}
          </Card>
          {create.error && <Text className="text-sm text-red-600">{errText(create.error)}</Text>}
          <Button title={t("setHomework")} loading={create.isPending} disabled={!sid || sections.length === 0 || !title.trim() || !text.trim()} onPress={() => create.mutate()} />
        </>
      )}
    </Screen>
  );
}

// =====================================================================
// Study material (shown on the Academics screen)
// =====================================================================

export function MaterialsCard() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const q = useQuery({ queryKey: ["materials"], queryFn: () => api.get<MaterialItem[]>("/materials") });
  const [err, setErr] = useState<string | null>(null);
  return (
    <Card title={t("studyMaterial")}>
      {q.isError ? <ErrorView error={q.error} /> : !q.data ? <Skeleton className="h-16" /> : q.data.length === 0 ? <Muted>{t("noMaterial")}</Muted> : q.data.map((m, i) => (
        <View key={m.id}>
          {i > 0 && <Divider />}
          <View className="gap-1 py-3">
            <View className="flex-row items-center justify-between"><Text className="flex-1 text-base font-medium text-ink dark:text-slate-100">{m.title}</Text><Badge>{m.materialType}</Badge></View>
            <Muted>{m.subjectName}{m.description ? ` · ${m.description}` : ""}</Muted>
            <View className="mt-1 flex-row flex-wrap gap-4">
              {m.file && <Pressable onPress={() => openPrivateFile(m.file!).catch((e) => setErr(errText(e)))} accessibilityRole="link" className="flex-row items-center gap-1">
                <FileText size={16} color={colors.primary} /><Text className="text-sm text-primary-700 dark:text-primary-100">{m.file.fileName}</Text></Pressable>}
              {m.linkUrl && <Pressable onPress={() => void Linking.openURL(m.linkUrl!)} accessibilityRole="link" className="flex-row items-center gap-1">
                <ExternalLink size={16} color={colors.primary} /><Text className="text-sm text-primary-700 dark:text-primary-100">{t("openLink")}</Text></Pressable>}
            </View>
          </View>
        </View>
      ))}
      {err && <Text className="text-xs text-red-600">{err}</Text>}
    </Card>
  );
}
