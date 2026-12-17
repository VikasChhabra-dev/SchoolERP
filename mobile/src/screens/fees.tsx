import { useQuery } from "@tanstack/react-query";
import { router, Stack, useLocalSearchParams } from "expo-router";
import { AlertTriangle, CheckCircle2, ChevronRight, FileDown, Wallet } from "lucide-react-native";
import { useState } from "react";
import { Alert, Platform, Pressable, Text, View } from "react-native";
import { Badge, Card, Divider, Empty, ErrorView, Loading, Muted, Screen } from "@/components/ui";
import { api, ApiError } from "@/lib/api";
import { openAuthorized } from "@/lib/files";
import { useI18n } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import { PayOnlineCard } from "@/screens/pay-online";
import type { FeeDemand, FeeSnapshot, MyPayslip, StudentFeeAccount } from "@/lib/types";

const INR = new Intl.NumberFormat("en-IN", { style: "currency", currency: "INR", maximumFractionDigits: 2, minimumFractionDigits: 0 });
export const inr = (v?: number | null) => (v === null || v === undefined ? "—" : INR.format(v));
const MODE: Record<string, string> = { Upi: "UPI", BankTransfer: "Bank transfer", CreditCard: "Credit card", DebitCard: "Debit card", NetBanking: "Net banking" };
const modeLabel = (m: string) => MODE[m] ?? m;
const errText = (e: unknown) => (e instanceof ApiError || e instanceof Error ? e.message : String(e));

function useDate() {
  const { locale } = useI18n();
  return (iso: string) => new Date(iso.length === 10 ? `${iso}T00:00:00` : iso).toLocaleDateString(locale, { day: "numeric", month: "short", year: "numeric" });
}

async function download(path: string, name: string, err: (m: string) => void) {
  try { await openAuthorized(path, name, "application/pdf", name); } catch (e) { err(errText(e)); }
}

function useAlert() {
  const { t } = useI18n();
  return (m: string) => (Platform.OS === "web" ? window.alert(m) : Alert.alert(t("error"), m));
}

/** Home card for a student or a parent's child: what is due and what was paid last. */
export function FeesHomeCard({ f, studentId }: { f: FeeSnapshot; studentId: string }) {
  const { t } = useI18n();
  const date = useDate();
  const { colors } = useTheme();
  const open = () => router.push({ pathname: "/fees", params: { studentId } });
  return (
    <Pressable onPress={open} accessibilityRole="button">
      <Card title={t("feeDues")} action={<ChevronRight size={18} color={colors.muted} />}>
        {f.outstanding <= 0 ? (
          <View className="flex-row items-center gap-2"><CheckCircle2 size={18} color="#059669" /><Text className="text-base text-emerald-700 dark:text-emerald-300">{t("allPaid")}</Text></View>
        ) : (
          <View className="flex-row gap-6">
            <View><Text className="text-2xl font-bold text-ink dark:text-white">{inr(f.outstanding)}</Text><Muted>{t("outstanding")}</Muted></View>
            {f.overdue > 0 && <View><Text className="text-2xl font-bold text-red-600">{inr(f.overdue)}</Text><Muted>{t("overdueAmount")}</Muted></View>}
          </View>
        )}
        {f.nextDueDate && <Muted className="mt-2">{t("nextDue")}: {inr(f.nextDueAmount)} · {date(f.nextDueDate)}</Muted>}
        {f.lastPaidAt && <Muted className="mt-1">{t("lastPayment")}: {inr(f.lastPaidAmount)} · {date(f.lastPaidAt)}</Muted>}
      </Card>
    </Pressable>
  );
}

function StatusTag({ d }: { d: FeeDemand }) {
  const { t } = useI18n();
  if (d.isOverdue) return <View className="self-start rounded-full bg-red-100 px-2.5 py-0.5"><Text className="text-xs font-medium text-red-800">{t("overdueTag")}</Text></View>;
  const tone = d.status === "Paid" ? "green" : d.status === "PartiallyPaid" ? "amber" : d.status === "Waived" ? "teal" : "slate";
  return <Badge tone={tone}>{t(`feeStatus_${d.status}`)}</Badge>;
}

/** Fees for one student: summary, installments and receipts (PDF). Parents pass the child's id. */
export function FeesScreen() {
  const { t } = useI18n();
  const date = useDate();
  const alert = useAlert();
  const { colors } = useTheme();
  const { studentId } = useLocalSearchParams<{ studentId: string }>();
  const [busy, setBusy] = useState<string>();
  const q = useQuery({ queryKey: ["fees", studentId], queryFn: () => api.get<StudentFeeAccount>(`/fees/students/${studentId}`), enabled: !!studentId });
  const a = q.data;
  const groups = (a?.demands ?? []).reduce<{ key: string; title: string; due: string; rows: FeeDemand[] }[]>((acc, d) => {
    const key = `${d.installmentName ?? d.description}|${d.dueDate}`;
    const g = acc.find((x) => x.key === key);
    if (g) g.rows.push(d); else acc.push({ key, title: d.installmentName ?? d.description, due: d.dueDate, rows: [d] });
    return acc;
  }, []);

  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("fees") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !a ? <Loading /> : (
        <>
          <Card>
            <Text className="text-xs font-semibold uppercase tracking-wide text-primary-700 dark:text-primary-100">{a.studentName} · {a.className} {a.sectionName} · {a.sessionName}</Text>
            <View className="mt-3 flex-row flex-wrap gap-2">
              {[[t("outstanding"), inr(a.summary.outstanding), ""], [t("overdueAmount"), inr(a.summary.overdue), a.summary.overdue ? "text-red-600" : ""],
                [t("paid"), inr(a.summary.paid), "text-emerald-700"], [t("lateFee"), inr(a.summary.lateFee), a.summary.lateFee ? "text-amber-700" : ""]].map(([l, v, c]) => (
                <View key={l} className="min-w-[45%] flex-1 rounded-xl bg-slate-50 px-3 py-2.5 dark:bg-slate-800/60">
                  <Text numberOfLines={1} adjustsFontSizeToFit className={`text-lg font-bold text-ink dark:text-white ${c}`}>{v}</Text>
                  <Text className="text-xs text-slate-500">{l}</Text>
                </View>
              ))}
            </View>
            {a.summary.overdue > 0 && <View className="mt-3 flex-row items-center gap-2"><AlertTriangle size={16} color="#DC2626" /><Text className="flex-1 text-sm text-red-700 dark:text-red-300">{t("payAtOffice")}</Text></View>}
          </Card>
          <PayOnlineCard studentId={studentId} />

          <Card title={t("installments")}>
            {groups.length === 0 ? <Muted>—</Muted> : groups.map((g, i) => {
              const out = g.rows.reduce((s, d) => s + d.outstanding, 0);
              const net = g.rows.reduce((s, d) => s + d.net, 0);
              const overdue = g.rows.some((d) => d.isOverdue);
              return (
                <View key={g.key}>
                  {i > 0 && <Divider />}
                  <View className="py-2.5">
                    <View className="flex-row items-start justify-between gap-2">
                      <View className="flex-1">
                        <Text className="text-base font-medium text-ink dark:text-slate-100">{g.title}</Text>
                        <Text className={`text-xs ${overdue ? "text-red-600" : "text-slate-500"}`}>{t("dueOn")} {date(g.due)}</Text>
                      </View>
                      <View className="items-end gap-1">
                        <Text className="text-base font-semibold text-ink dark:text-white">{out > 0 ? inr(out) : inr(net)}</Text>
                        {out > 0 ? (overdue ? <StatusTag d={g.rows.find((d) => d.isOverdue)!} /> : <Badge>{t("feeStatus_Unpaid")}</Badge>) : <Badge tone="green">{t("feeStatus_Paid")}</Badge>}
                      </View>
                    </View>
                    <View className="mt-1.5 gap-0.5">
                      {g.rows.map((d) => (
                        <View key={d.id} className="flex-row justify-between">
                          <Text className="flex-1 text-xs text-slate-500">{d.headName}{d.discount ? ` (−${inr(d.discount)})` : ""}{d.lateFee ? ` (+${inr(d.lateFee)} ${t("lateFee").toLowerCase()})` : ""}</Text>
                          <Text className="text-xs text-slate-500">{d.outstanding > 0 && d.paid > 0 ? `${inr(d.paid)} / ` : ""}{inr(d.net)}</Text>
                        </View>
                      ))}
                    </View>
                  </View>
                </View>
              );
            })}
          </Card>

          <Card title={t("payments")}>
            {a.payments.filter((p) => !p.isReversal).length === 0 ? <Muted>{t("noPayments")}</Muted> : a.payments.filter((p) => !p.isReversal).map((p, i) => (
              <View key={p.id}>
                {i > 0 && <Divider />}
                <Pressable disabled={!p.receiptId || busy === p.id} accessibilityRole="button" className="flex-row items-center gap-3 py-2.5"
                  onPress={async () => { setBusy(p.id); await download(`/fees/receipts/${p.receiptId}/pdf`, `receipt-${(p.receiptNumber ?? p.id).replace(/\//g, "-")}.pdf`, alert); setBusy(undefined); }}>
                  <View className="h-10 w-10 items-center justify-center rounded-xl bg-primary-50 dark:bg-primary-700/30"><Wallet size={20} color={colors.primary} /></View>
                  <View className="flex-1 gap-0.5">
                    <Text className={`text-base font-medium ${p.isCancelled ? "text-slate-400 line-through" : "text-ink dark:text-slate-100"}`}>{inr(p.amount)}</Text>
                    <Text className="text-xs text-slate-500">{date(p.paidAt)} · {modeLabel(p.mode)}{p.receiptNumber ? ` · ${p.receiptNumber}` : ""}</Text>
                    {p.isCancelled && <Text className="text-xs text-red-600">{t("receiptCancelled")}</Text>}
                    {p.refunded > 0 && <Text className="text-xs text-amber-700">{t("refunded")} {inr(p.refunded)}</Text>}
                  </View>
                  {p.receiptId && <FileDown size={18} color={colors.muted} />}
                </Pressable>
              </View>
            ))}
          </Card>

          {a.concessions.some((c) => c.isActive) && (
            <Card title={t("concessions")}>
              {a.concessions.filter((c) => c.isActive).map((c) => (
                <Text key={c.id} className="text-sm text-ink dark:text-slate-100">{c.kind === "StaffWard" ? "Staff ward" : c.kind} · {c.type === "Percentage" ? `${c.value}%` : inr(c.value)}{c.headName ? ` · ${c.headName}` : ""}</Text>
              ))}
            </Card>
          )}
        </>
      )}
    </Screen>
  );
}

/** Teacher's own payslips (finalized months), each downloadable as a PDF. */
export function PayslipsScreen() {
  const { t, locale } = useI18n();
  const alert = useAlert();
  const { colors } = useTheme();
  const [busy, setBusy] = useState<string>();
  const q = useQuery({ queryKey: ["my-payslips"], queryFn: () => api.get<MyPayslip[]>("/payroll/my-payslips") });
  const month = (y: number, m: number) => new Date(y, m - 1, 1).toLocaleDateString(locale, { month: "long", year: "numeric" });
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("myPayslips") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : q.data.length === 0 ? <Empty title={t("noPayslips")} /> : (
        <Card>
          {q.data.map((s, i) => (
            <View key={s.salaryId}>
              {i > 0 && <Divider />}
              <Pressable accessibilityRole="button" disabled={busy === s.salaryId} className="flex-row items-center gap-3 py-3"
                onPress={async () => { setBusy(s.salaryId); await download(`/payroll/salaries/${s.salaryId}/payslip/pdf`, `payslip-${s.year}-${String(s.month).padStart(2, "0")}.pdf`, alert); setBusy(undefined); }}>
                <View className="flex-1 gap-0.5">
                  <Text className={`text-base font-medium ${s.isReversed ? "text-slate-400" : "text-ink dark:text-slate-100"}`}>{month(s.year, s.month)}</Text>
                  <Text className="text-xs text-slate-500">{t("gross")} {inr(s.grossEarnings)} · {t("deductions")} {inr(s.deductions)}</Text>
                  <Text className={`text-xs ${s.isReversed ? "text-slate-500" : s.paidOn ? "text-emerald-700" : "text-amber-700"}`}>
                    {s.isReversed ? t("superseded") : s.paidOn ? `${t("paid")} ${new Date(`${s.paidOn}T00:00:00`).toLocaleDateString(locale, { day: "numeric", month: "short" })}` : t("notPaidYet")}
                  </Text>
                </View>
                <View className="items-end">
                  <Text className={`text-base font-semibold ${s.isReversed ? "text-slate-400 line-through" : "text-ink dark:text-white"}`}>{inr(s.netPay)}</Text>
                  <Muted className="text-xs">{t("netPay")}</Muted>
                </View>
                <FileDown size={18} color={colors.muted} />
              </Pressable>
            </View>
          ))}
        </Card>
      )}
    </Screen>
  );
}
