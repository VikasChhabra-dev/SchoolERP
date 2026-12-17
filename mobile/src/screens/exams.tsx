import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { router, Stack, useLocalSearchParams } from "expo-router";
import { Award, ChevronRight, ClipboardList, Download, FileText } from "lucide-react-native";
import { useState } from "react";
import { Alert, Platform, Pressable, Switch, Text, TextInput, View } from "react-native";
import { Badge, Button, Card, Divider, Empty, ErrorView, Loading, Muted, Screen } from "@/components/ui";
import { api, ApiError } from "@/lib/api";
import { openAuthorized } from "@/lib/files";
import { useI18n } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import type { ExamSnapshot, MarksSheetView, PublishedResult, ReportCardView, ResultStatus, SheetListItem, StudentExams, UpcomingPaper } from "@/lib/types";

const errText = (e: unknown) => (e instanceof ApiError || e instanceof Error ? e.message : String(e));
const num = (v?: number | null) => (v == null ? "—" : Number.isInteger(v) ? String(v) : v.toFixed(1));
const hhmm = (t: string) => t.slice(0, 5);

function useDay() {
  const { locale } = useI18n();
  return (iso: string) => new Date(`${iso}T00:00:00`).toLocaleDateString(locale, { weekday: "short", day: "numeric", month: "short" });
}

const STATUS_TONE: Record<ResultStatus, "slate" | "amber" | "green" | "blue"> = { Draft: "slate", Submitted: "amber", Approved: "green", Published: "blue" };

export function SheetStatus({ status, returned }: { status: ResultStatus; returned?: boolean }) {
  const { t } = useI18n();
  if (returned && status === "Draft") return <View className="self-start rounded-full bg-red-100 px-2.5 py-0.5"><Text className="text-xs font-medium text-red-800">{t("returned")}</Text></View>;
  return <Badge tone={STATUS_TONE[status]}>{t(`status_${status}`)}</Badge>;
}

function PassTag({ passed }: { passed: boolean }) {
  const { t } = useI18n();
  return passed
    ? <View className="self-start rounded-full bg-emerald-100 px-2.5 py-0.5"><Text className="text-xs font-medium text-emerald-800">{t("pass")}</Text></View>
    : <View className="self-start rounded-full bg-red-100 px-2.5 py-0.5"><Text className="text-xs font-medium text-red-800">{t("needsImprovement")}</Text></View>;
}

const openReport = (examId: string, studentId: string) =>
  router.push({ pathname: "/report-card/[examId]", params: { examId, studentId } });

function PaperRow({ p }: { p: UpcomingPaper }) {
  const day = useDay();
  const { t } = useI18n();
  return (
    <View className="flex-row items-center gap-3">
      <View className="h-11 w-11 items-center justify-center rounded-xl bg-primary-50 dark:bg-primary-700/30">
        <Text className="text-xs font-semibold text-primary-700 dark:text-primary-100">{new Date(`${p.examDate}T00:00:00`).getDate()}</Text>
      </View>
      <View className="flex-1">
        <Text className="text-base text-ink dark:text-slate-100">{p.subjectName}</Text>
        <Text className="text-xs text-slate-500">{day(p.examDate)} · {hhmm(p.startTime)}–{hhmm(p.endTime)} · {num(p.maxMarks)} {t("marks")}</Text>
      </View>
    </View>
  );
}

function ResultRow({ r, onPress }: { r: PublishedResult; onPress: () => void }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  return (
    <Pressable onPress={onPress} accessibilityRole="button" className="flex-row items-center gap-3 py-2.5">
      <View className="h-10 w-10 items-center justify-center rounded-xl bg-secondary-50 dark:bg-teal-900/40"><Award size={20} color={colors.primary} /></View>
      <View className="flex-1 gap-0.5">
        <Text className="text-base font-medium text-ink dark:text-slate-100">{r.examName}</Text>
        <Text className="text-xs text-slate-500">{num(r.percentage)}%{r.grade ? ` · ${t("grade")} ${r.grade}` : ""}{r.classRank ? ` · ${t("classRank")} ${r.classRank}` : ""}</Text>
        <PassTag passed={r.passed} />
      </View>
      <ChevronRight size={18} color={colors.muted} />
    </Pressable>
  );
}

/** Academics tab: date sheet, published results and the weighted session percentage. */
export function StudentExamsSection({ studentId }: { studentId?: string }) {
  const { t } = useI18n();
  const q = useQuery({
    queryKey: ["exams-student", studentId ?? "me"],
    queryFn: () => api.get<StudentExams>(`/exams/student${studentId ? `?studentId=${studentId}` : ""}`),
  });
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  if (!q.data) return <Loading />;
  const d = q.data;
  const byExam = d.upcoming.reduce<Record<string, UpcomingPaper[]>>((m, p) => ((m[p.examName] ??= []).push(p), m), {});
  return (
    <>
      <Card title={t("dateSheet")}>
        {d.upcoming.length === 0 ? <Muted>{t("noUpcomingExams")}</Muted> : Object.entries(byExam).map(([name, papers], i) => (
          <View key={name} className={i > 0 ? "mt-4" : ""}>
            <Text className="mb-2 text-xs font-semibold uppercase tracking-wide text-primary-700 dark:text-primary-100">{name}</Text>
            <View className="gap-3">{papers.map((p) => <PaperRow key={`${p.examId}-${p.subjectName}`} p={p} />)}</View>
          </View>
        ))}
      </Card>
      <Card title={t("results")}>
        {d.weightedPercentage != null && (
          <View className="mb-2 flex-row items-center justify-between rounded-xl bg-slate-50 px-3 py-2.5 dark:bg-slate-800/60">
            <Text className="text-sm text-slate-500">{t("sessionResult")}</Text>
            <Text className="text-sm font-semibold text-ink dark:text-slate-100">{num(d.weightedPercentage)}%{d.weightedGrade ? ` · ${d.weightedGrade}` : ""}</Text>
          </View>
        )}
        {d.results.length === 0 ? <Muted>{t("noResults")}</Muted> : d.results.map((r, i) => (
          <View key={r.examId}>{i > 0 && <Divider />}<ResultRow r={r} onPress={() => openReport(r.examId, d.studentId)} /></View>
        ))}
      </Card>
    </>
  );
}

/** Home card: next papers and the latest published result. */
export function ExamsHomeCard({ e, studentId, parent }: { e: ExamSnapshot; studentId: string; parent: boolean }) {
  const { t } = useI18n();
  if (e.nextPapers.length === 0 && !e.latestResult) return null;
  return (
    <Card title={t("exams")} action={<Pressable onPress={() => router.push(parent ? "/parent/academics" : "/student/academics")} accessibilityRole="link">
      <Text className="text-sm text-primary-700 dark:text-primary-100">{t("seeAll")}</Text></Pressable>}>
      {e.nextPapers.length > 0 && (
        <View className="gap-3">
          <Muted>{t("nextExam")} · {e.nextPapers[0].examName}</Muted>
          {e.nextPapers.map((p) => <PaperRow key={`${p.examId}-${p.subjectName}`} p={p} />)}
        </View>
      )}
      {e.latestResult && (
        <View className={e.nextPapers.length > 0 ? "mt-3" : ""}>
          <Muted>{t("latestResult")}</Muted>
          <ResultRow r={e.latestResult} onPress={() => openReport(e.latestResult!.examId, studentId)} />
        </View>
      )}
    </Card>
  );
}

// ---------------- Report card ----------------

function Box({ label, value }: { label: string; value: string }) {
  return (
    <View className="min-w-[45%] flex-1 rounded-xl bg-slate-50 px-3 py-2.5 dark:bg-slate-800/60">
      <Text numberOfLines={1} adjustsFontSizeToFit className="text-lg font-bold text-ink dark:text-white">{value}</Text>
      <Text className="text-xs text-slate-500">{label}</Text>
    </View>
  );
}

export function ReportCardScreen() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const { examId, studentId } = useLocalSearchParams<{ examId: string; studentId: string }>();
  const [busy, setBusy] = useState(false);
  const q = useQuery({ queryKey: ["report-card", examId, studentId], queryFn: () => api.get<ReportCardView>(`/exams/${examId}/report-cards/${studentId}`) });
  const r = q.data;

  const download = async () => {
    if (!r) return;
    setBusy(true);
    try {
      const name = `report-card-${r.admissionNumber}-${r.examName}`.replace(/[^\w-]+/g, "-") + ".pdf";
      await openAuthorized(`/exams/${examId}/report-cards/${studentId}/pdf`, name, "application/pdf", name);
    } catch (e) {
      if (Platform.OS === "web") window.alert(errText(e)); else Alert.alert(t("error"), errText(e));
    } finally { setBusy(false); }
  };

  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("reportCard") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !r ? <Loading /> : (
        <>
          <Card>
            <Text className="text-xs font-semibold uppercase tracking-wide text-primary-700 dark:text-primary-100">{r.examName} · {r.sessionName}</Text>
            <Text className="mt-1 text-lg font-bold text-ink dark:text-white">{r.studentName}</Text>
            <Muted>{r.className ? `${r.className} ${r.sectionName ?? ""}` : "—"}{r.rollNumber ? ` · ${t("roll")} ${r.rollNumber}` : ""} · {t("admissionNo")} {r.admissionNumber}</Muted>
            <View className="mt-3 flex-row flex-wrap gap-2">
              <Box label={t("total")} value={`${num(r.totalObtained)}/${num(r.totalMax)}`} />
              <Box label={t("percentage")} value={`${num(r.percentage)}%`} />
              <Box label={t("grade")} value={r.overallGrade ?? "—"} />
              {r.classRank != null && <Box label={t("classRank")} value={`${r.classRank}/${r.classSize}`} />}
              {r.workingDays != null && <Box label={t("attendanceDays")} value={`${r.presentDays ?? 0}/${r.workingDays}`} />}
            </View>
            <View className="mt-3 flex-row items-center gap-2"><Text className="text-sm text-slate-500">{t("result")}</Text><PassTag passed={r.passed} />
              {r.gradeRemark && <Muted>· {r.gradeRemark}</Muted>}</View>
          </Card>

          <Card title={t("subjects")}>
            {r.subjects.map((s, i) => (
              <View key={s.subjectId}>
                {i > 0 && <Divider />}
                <View className="flex-row items-center gap-3 py-2">
                  <View className="flex-1 gap-0.5">
                    <Text className="text-base text-ink dark:text-slate-100">{s.subjectName}</Text>
                    <Text className="text-xs text-slate-500">
                      {s.practicalMarks != null ? `${t("theory")} ${num(s.theoryMarks)} · ${t("practical")} ${num(s.practicalMarks)} · ` : ""}
                      {s.classHighest != null ? `${t("classHighest")} ${num(s.classHighest)}` : ""}
                    </Text>
                  </View>
                  <View className="items-end">
                    <Text className={`text-base font-semibold ${s.passed || s.isExempt ? "text-ink dark:text-white" : "text-red-600"}`}>
                      {s.isExempt ? t("exempt") : s.isAbsent ? t("absentShort") : `${num(s.total)}/${num(s.maxMarks)}`}
                    </Text>
                    {s.grade && <Muted className="text-xs">{s.grade}</Muted>}
                  </View>
                </View>
              </View>
            ))}
          </Card>

          {(r.teacherRemarks || r.principalRemarks) && (
            <Card title={t("remarks")}>
              {r.teacherRemarks && <View className="gap-0.5"><Muted className="text-xs">{t("classTeacherRemarks")}</Muted><Text className="text-base text-ink dark:text-slate-100">{r.teacherRemarks}</Text></View>}
              {r.principalRemarks && <View className={`gap-0.5 ${r.teacherRemarks ? "mt-3" : ""}`}><Muted className="text-xs">{t("principalRemarks")}</Muted><Text className="text-base text-ink dark:text-slate-100">{r.principalRemarks}</Text></View>}
            </Card>
          )}

          <Button title={t("downloadPdf")} icon={<Download size={18} color="#fff" />} loading={busy} onPress={() => void download()} />
          <View className="flex-row items-center justify-center gap-1"><FileText size={14} color={colors.muted} /><Muted className="text-xs">PDF</Muted></View>
        </>
      )}
    </Screen>
  );
}

// ---------------- Teacher: marks entry ----------------

export function MarksHomeCard({ count }: { count: number }) {
  const { t } = useI18n();
  return (
    <Pressable onPress={() => router.push("/marks")} accessibilityRole="button">
      <Card title={t("marksEntry")} action={count > 0 ? <Badge tone="amber">{count}</Badge> : undefined}>
        <Muted>{count} {t("marksToEnter")}</Muted>
      </Card>
    </Pressable>
  );
}

export function SheetListScreen() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const day = useDay();
  const q = useQuery({ queryKey: ["marks-sheets"], queryFn: () => api.get<SheetListItem[]>("/exams/sheets") });
  const groups = (q.data ?? []).reduce<Record<string, SheetListItem[]>>((m, s) => ((m[s.examName] ??= []).push(s), m), {});
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("marksEntry") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : q.data.length === 0 ? <Empty title={t("noSheets")} /> :
        Object.entries(groups).map(([exam, sheets]) => (
          <Card key={exam} title={exam}>
            {sheets.map((s, i) => (
              <View key={`${s.paperId}-${s.sectionId}`}>
                {i > 0 && <Divider />}
                <Pressable accessibilityRole="button" className="flex-row items-center gap-3 py-2.5"
                  onPress={() => router.push({ pathname: "/marks/[paperId]/[sectionId]", params: { paperId: s.paperId, sectionId: s.sectionId } })}>
                  <View className="h-10 w-10 items-center justify-center rounded-xl bg-primary-50 dark:bg-primary-700/30"><ClipboardList size={20} color={colors.primary} /></View>
                  <View className="flex-1 gap-0.5">
                    <Text className="text-base font-medium text-ink dark:text-slate-100">{s.subjectName} · {s.className} {s.sectionName}</Text>
                    <Text className="text-xs text-slate-500">{day(s.examDate)} · {s.entered}/{s.students} {t("entered")}</Text>
                  </View>
                  <SheetStatus status={s.status} returned={!!s.returnReason} />
                </Pressable>
              </View>
            ))}
          </Card>
        ))}
    </Screen>
  );
}

type Draft = { theory: string; practical: string; absent: boolean; exempt: boolean; remarks?: string };
const toStr = (v?: number) => (v == null ? "" : String(v));

type Msg = { ok: boolean; text: string } | undefined;

function SheetEditor({ sheet, paperId, sectionId, msg, setMsg }: { sheet: MarksSheetView; paperId: string; sectionId: string; msg: Msg; setMsg: (m: Msg) => void }) {
  const { t } = useI18n();
  const qc = useQueryClient();
  const [rows, setRows] = useState<Record<string, Draft>>(() => Object.fromEntries(sheet.students.map((s) =>
    [s.studentId, { theory: toStr(s.theoryMarks), practical: toStr(s.practicalMarks), absent: s.isAbsent, exempt: s.isExempt, remarks: s.remarks }])));
  const hasPractical = sheet.maxPracticalMarks > 0;
  const editable = sheet.canEdit;
  const set = (id: string, p: Partial<Draft>) => { setMsg(undefined); setRows((r) => ({ ...r, [id]: { ...r[id], ...p } })); };

  const invalid = (v: string, max: number) => v.trim() !== "" && (isNaN(Number(v)) || Number(v) < 0 || Number(v) > max);
  const anyInvalid = sheet.students.some((s) => { const r = rows[s.studentId]; return !r.absent && !r.exempt && (invalid(r.theory, sheet.maxTheoryMarks) || (hasPractical && invalid(r.practical, sheet.maxPracticalMarks))); });
  const entered = sheet.students.filter((s) => { const r = rows[s.studentId]; return r.absent || r.exempt || r.theory.trim() !== ""; }).length;

  const body = () => ({
    entries: sheet.students.map((s) => {
      const r = rows[s.studentId];
      const blank = r.absent || r.exempt;
      return { studentId: s.studentId, theoryMarks: blank || r.theory.trim() === "" ? null : Number(r.theory),
        practicalMarks: blank || !hasPractical || r.practical.trim() === "" ? null : Number(r.practical), isAbsent: r.absent, isExempt: r.exempt, remarks: r.remarks ?? null };
    }),
  });
  const path = `/exams/papers/${paperId}/sections/${sectionId}`;
  const after = (v: MarksSheetView, text: string) => {
    qc.setQueryData(["marks-sheet", paperId, sectionId], v);
    void qc.invalidateQueries({ queryKey: ["marks-sheets"] });
    void qc.invalidateQueries({ queryKey: ["teacher-dashboard"] });
    setMsg({ ok: true, text });
  };
  const save = useMutation({ mutationFn: () => api.put<MarksSheetView>(path, body()), onSuccess: (v) => after(v, t("saved")), onError: (e) => setMsg({ ok: false, text: errText(e) }) });
  const submit = useMutation({
    mutationFn: async () => { await api.put<MarksSheetView>(path, body()); return api.post<MarksSheetView>(`${path}/submit`, {}); },
    onSuccess: (v) => after(v, t("status_Submitted")), onError: (e) => setMsg({ ok: false, text: errText(e) }),
  });

  return (
    <>
      <Card>
        <Text className="text-xs font-semibold uppercase tracking-wide text-primary-700 dark:text-primary-100">{sheet.examName}</Text>
        <Text className="mt-1 text-lg font-bold text-ink dark:text-white">{sheet.subjectName} · {sheet.className} {sheet.sectionName}</Text>
        <Muted>{t("theory")} {num(sheet.maxTheoryMarks)}{hasPractical ? ` · ${t("practical")} ${num(sheet.maxPracticalMarks)}` : ""} · {t("passMarks")} {num(sheet.passingMarks)}</Muted>
        <View className="mt-2 flex-row items-center gap-2"><SheetStatus status={sheet.status} returned={!!sheet.returnReason} /><Muted>{entered}/{sheet.students.length} {t("entered")}</Muted></View>
        {sheet.returnReason && sheet.status === "Draft" && <Text className="mt-2 text-sm text-red-700 dark:text-red-300">{t("returned")}: {sheet.returnReason}</Text>}
      </Card>

      <Card>
        {sheet.students.map((s, i) => {
          const r = rows[s.studentId];
          const blank = r.absent || r.exempt;
          return (
            <View key={s.studentId}>
              {i > 0 && <Divider />}
              <View className="gap-2 py-2.5">
                <Text className="text-base font-medium text-ink dark:text-slate-100">{s.rollNumber ? `${s.rollNumber}. ` : ""}{s.fullName}</Text>
                <View className="flex-row items-center gap-2">
                  <TextInput value={blank ? "" : r.theory} editable={editable && !blank} keyboardType="decimal-pad" placeholder={blank ? "—" : `/${num(sheet.maxTheoryMarks)}`}
                    accessibilityLabel={`${s.fullName} ${t("theory")}`} onChangeText={(v) => set(s.studentId, { theory: v })}
                    className={`w-20 rounded-lg border px-3 py-2 text-base text-ink dark:text-white ${invalid(r.theory, sheet.maxTheoryMarks) && !blank ? "border-red-500" : "border-slate-300 dark:border-slate-700"}`} />
                  {hasPractical && <TextInput value={blank ? "" : r.practical} editable={editable && !blank} keyboardType="decimal-pad" placeholder={blank ? "—" : `/${num(sheet.maxPracticalMarks)}`}
                    accessibilityLabel={`${s.fullName} ${t("practical")}`} onChangeText={(v) => set(s.studentId, { practical: v })}
                    className={`w-20 rounded-lg border px-3 py-2 text-base text-ink dark:text-white ${invalid(r.practical, sheet.maxPracticalMarks) && !blank ? "border-red-500" : "border-slate-300 dark:border-slate-700"}`} />}
                  <View className="flex-1 flex-row items-center justify-end gap-1">
                    <Text className="text-xs text-slate-500">{t("absentShort")}</Text>
                    <Switch value={r.absent} disabled={!editable} onValueChange={(v) => set(s.studentId, { absent: v, exempt: v ? false : r.exempt })} />
                    <Text className="ml-1 text-xs text-slate-500">{t("exempt")}</Text>
                    <Switch value={r.exempt} disabled={!editable} onValueChange={(v) => set(s.studentId, { exempt: v, absent: v ? false : r.absent })} />
                  </View>
                </View>
              </View>
            </View>
          );
        })}
      </Card>

      {msg && <Text className={`text-center text-sm ${msg.ok ? "text-emerald-700" : "text-red-600"}`}>{msg.text}</Text>}
      {editable && (
        <View className="gap-2">
          <Button title={t("saveDraft")} variant="secondary" loading={save.isPending} disabled={anyInvalid || submit.isPending} onPress={() => save.mutate()} />
          <Button title={t("submitForApproval")} loading={submit.isPending} disabled={anyInvalid || save.isPending || entered < sheet.students.length} onPress={() => submit.mutate()} />
        </View>
      )}
    </>
  );
}

export function MarksSheetScreen() {
  const { t } = useI18n();
  const { paperId, sectionId } = useLocalSearchParams<{ paperId: string; sectionId: string }>();
  const [msg, setMsg] = useState<Msg>();
  const q = useQuery({ queryKey: ["marks-sheet", paperId, sectionId], queryFn: () => api.get<MarksSheetView>(`/exams/papers/${paperId}/sections/${sectionId}`) });
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("marksEntry") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> :
        <SheetEditor key={`${q.data.status}-${q.dataUpdatedAt}`} sheet={q.data} paperId={paperId} sectionId={sectionId} msg={msg} setMsg={setMsg} />}
    </Screen>
  );
}
