import { useQuery, useQueryClient } from "@tanstack/react-query";
import * as Linking from "expo-linking";
import * as WebBrowser from "expo-web-browser";
import { CheckCircle2, Clock, CreditCard, FileDown, XCircle } from "lucide-react-native";
import { useState } from "react";
import { Pressable, Text, View } from "react-native";
import { Badge, Button, Card, Divider, Muted } from "@/components/ui";
import { api, ApiError } from "@/lib/api";
import { openAuthorized } from "@/lib/files";
import { useFormat, useI18n } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import type { CheckoutStart, PayOptions, TransactionResult } from "@/lib/types";

const INR = new Intl.NumberFormat("en-IN", { style: "currency", currency: "INR", maximumFractionDigits: 2, minimumFractionDigits: 0 });
const inr = (v: number) => INR.format(v);
const errText = (e: unknown) => (e instanceof ApiError || e instanceof Error ? e.message : String(e));
const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

/**
 * "Pay online" on the fee screen. The amount always comes from the server: the app only says which installments.
 * Checkout runs on the school server's hosted page in the system browser (card/UPI details never touch the app),
 * which sends the parent back to schoolerp://payment; the app then asks the server where the payment stands.
 */
export function PayOnlineCard({ studentId }: { studentId: string }) {
  const { t } = useI18n();
  const fmt = useFormat();
  const { colors } = useTheme();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ["pay-options", studentId], queryFn: () => api.get<PayOptions>(`/payments/options?studentId=${studentId}`) });
  const [picked, setPicked] = useState<Set<string> | null>(null);   // null = the server's suggestion
  const [stage, setStage] = useState<"idle" | "opening" | "checking">("idle");
  const [result, setResult] = useState<TransactionResult>();
  const [error, setError] = useState<string>();

  const o = q.data;
  if (!o) return null;
  if (!o.enabled) return o.outstanding > 0 ? <Card title={t("payOnline")}><Muted>{t("payOff")}</Muted></Card> : null;
  if (!o.canPay && o.recent.length === 0) return o.reason && o.outstanding > 0 ? <Card title={t("payOnline")}><Muted>{o.reason}</Muted></Card> : null;

  const chosen = picked ?? new Set(o.groups.filter((g) => g.suggestedByDefault).map((g) => g.key));
  const total = o.groups.filter((g) => chosen.has(g.key)).reduce((s, g) => s + g.amount, 0);
  const toggle = (key: string) => { const n = new Set(chosen); if (n.has(key)) n.delete(key); else n.add(key); setPicked(n); setResult(undefined); setError(undefined); };
  const refreshAll = () => Promise.all([qc.invalidateQueries({ queryKey: ["fees", studentId] }), qc.invalidateQueries({ queryKey: ["pay-options", studentId] }), qc.invalidateQueries({ queryKey: ["me"] })]);

  const pay = async () => {
    setError(undefined); setResult(undefined);
    const demandIds = o.groups.filter((g) => chosen.has(g.key)).flatMap((g) => g.demandIds);
    if (demandIds.length === 0) { setError(t("payNothing")); return; }
    setStage("opening");
    try {
      const start = await api.post<CheckoutStart>("/payments/orders", { studentId, demandIds });
      const back = Linking.createURL("payment");
      await WebBrowser.openAuthSessionAsync(`${start.checkoutUrl}?r=${encodeURIComponent(back)}`, back);
      // Whatever happened in the browser (paid, closed, back button), ask the server; it checks with the gateway.
      setStage("checking");
      let r = await api.post<TransactionResult>(`/payments/transactions/${start.transactionId}/check`);
      for (let i = 0; i < 5 && (r.status === "Initiated" || r.status === "Pending"); i++) {
        await sleep(1500);
        r = await api.post<TransactionResult>(`/payments/transactions/${start.transactionId}/check`);
      }
      setResult(r); setPicked(null);
      await refreshAll();
    } catch (e) { setError(errText(e)); } finally { setStage("idle"); }
  };

  const receipt = async (id: string, num?: string | null) => {
    try { await openAuthorized(`/fees/receipts/${id}/pdf`, `receipt-${(num ?? id).replace(/\//g, "-")}.pdf`, "application/pdf", num ?? "receipt"); } catch (e) { setError(errText(e)); }
  };

  return (
    <Card title={t("payOnline")} action={o.testMode ? <Badge tone="amber">TEST</Badge> : undefined}>
      {result && <ResultBox r={result} onReceipt={receipt} onRetry={() => setResult(undefined)} />}
      {!result && o.canPay && o.groups.length > 0 && (
        <>
          <Muted className="mb-1">{t("payChoose")}</Muted>
          {o.groups.map((g, i) => {
            const on = chosen.has(g.key);
            return (
              <View key={g.key}>
                {i > 0 && <Divider />}
                <Pressable accessibilityRole="checkbox" accessibilityState={{ checked: on }} onPress={() => toggle(g.key)} className="flex-row items-center gap-3 py-2.5">
                  <View className={`h-6 w-6 items-center justify-center rounded-md border-2 ${on ? "border-primary-600 bg-primary-600" : "border-slate-300 dark:border-slate-600"}`}>
                    {on && <Text className="text-xs font-bold text-white">✓</Text>}
                  </View>
                  <View className="flex-1">
                    <Text className="text-base font-medium text-ink dark:text-slate-100">{g.title}</Text>
                    <Text className={`text-xs ${g.isOverdue ? "text-red-600" : "text-slate-500"}`}>{t("dueOn")} {fmt.date(g.dueDate)}{g.isOverdue ? ` · ${t("overdueTag")}` : ""}</Text>
                  </View>
                  <Text className="text-base font-semibold text-ink dark:text-white">{inr(g.amount)}</Text>
                </Pressable>
              </View>
            );
          })}
          <View className="mt-2 flex-row items-center justify-between border-t border-slate-200 pt-3 dark:border-slate-700">
            <Text className="text-base text-slate-600 dark:text-slate-300">{t("payTotal")}</Text>
            <Text className="text-xl font-bold text-ink dark:text-white">{inr(total)}</Text>
          </View>
          {o.groups.some((g) => g.isOverdue && chosen.has(g.key)) && <Muted className="mt-1">{t("payLateNote")}</Muted>}
          {o.testMode && <Muted className="mt-1">{t("payTest")}</Muted>}
          <Button className="mt-3" title={stage === "opening" ? t("payOpening") : stage === "checking" ? t("payChecking") : t("payNow").replace("{amount}", inr(total))}
            icon={<CreditCard size={18} color="#fff" />} loading={stage !== "idle"} disabled={total <= 0} onPress={() => void pay()} />
        </>
      )}
      {!o.canPay && o.reason && <Muted>{o.reason}</Muted>}
      {error && <Text className="mt-2 text-sm text-red-600">{error}</Text>}
      {o.recent.length > 0 && (
        <View className="mt-4">
          <Text className="mb-1 text-xs font-semibold uppercase tracking-wide text-slate-500">{t("payRecent")}</Text>
          {o.recent.slice(0, 5).map((m) => (
            <Pressable key={m.id} disabled={!m.receiptId} onPress={() => m.receiptId && void receipt(m.receiptId, m.receiptNumber)} className="flex-row items-center gap-2 py-1.5">
              {m.status === "Success" ? <CheckCircle2 size={16} color="#059669" /> : m.status === "Failed" ? <XCircle size={16} color="#DC2626" /> : <Clock size={16} color={colors.muted} />}
              <Text className="flex-1 text-sm text-ink dark:text-slate-100">{inr(m.amount)} · {fmt.date(m.createdAt)}</Text>
              <Text className="text-xs text-slate-500">{m.receiptNumber ?? t(`payStatus_${m.status}`)}</Text>
              {m.receiptId && <FileDown size={16} color={colors.muted} />}
            </Pressable>
          ))}
        </View>
      )}
    </Card>
  );
}

function ResultBox({ r, onReceipt, onRetry }: { r: TransactionResult; onReceipt: (id: string, num?: string | null) => void; onRetry: () => void }) {
  const { t } = useI18n();
  if (r.status === "Success") return (
    <View className="mb-3 rounded-xl bg-emerald-50 p-3 dark:bg-emerald-900/30">
      <View className="flex-row items-center gap-2"><CheckCircle2 size={20} color="#059669" /><Text className="text-base font-semibold text-emerald-800 dark:text-emerald-200">{t("paySuccess")} · {inr(r.amount)}</Text></View>
      {r.receiptNumber && <Text className="mt-1 text-sm text-emerald-800 dark:text-emerald-200">{t("receipt")} {r.receiptNumber}</Text>}
      {r.needsReview && <Text className="mt-1 text-sm text-amber-800 dark:text-amber-200">{t("payReview")}</Text>}
      {r.receiptId && <Button className="mt-2" variant="secondary" title={t("payDownload")} icon={<FileDown size={18} color="#2563EB" />} onPress={() => onReceipt(r.receiptId!, r.receiptNumber)} />}
    </View>
  );
  if (r.status === "Failed" || r.status === "Cancelled") return (
    <View className="mb-3 rounded-xl bg-red-50 p-3 dark:bg-red-900/30">
      <View className="flex-row items-center gap-2"><XCircle size={20} color="#DC2626" /><Text className="text-base font-semibold text-red-800 dark:text-red-200">{t("payFailed")}</Text></View>
      {r.message && <Text className="mt-1 text-sm text-red-800 dark:text-red-200">{r.message}</Text>}
      <Button className="mt-2" variant="secondary" title={t("payAgain")} onPress={onRetry} />
    </View>
  );
  return (
    <View className="mb-3 rounded-xl bg-amber-50 p-3 dark:bg-amber-900/30">
      <View className="flex-row items-center gap-2"><Clock size={20} color="#B45309" /><Text className="text-base font-semibold text-amber-800 dark:text-amber-200">{t(`payStatus_${r.status}`)}</Text></View>
      <Text className="mt-1 text-sm text-amber-800 dark:text-amber-200">{t("payPendingNote")}</Text>
    </View>
  );
}
