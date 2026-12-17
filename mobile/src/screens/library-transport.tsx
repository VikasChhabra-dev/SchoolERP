import { useQuery, useQueryClient } from "@tanstack/react-query";
import { router, Stack, useLocalSearchParams } from "expo-router";
import { BookOpen, Bus, MapPin, Navigation, Phone, Search } from "lucide-react-native";
import { useEffect, useState } from "react";
import { Alert, Linking, Platform, Pressable, Text, View } from "react-native";
import { Badge, Button, Card, Divider, Empty, ErrorView, Input, Loading, Muted, Screen } from "@/components/ui";
import { api } from "@/lib/api";
import { useI18n, type TKey } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import type { BookListItem, LoanView, MyLibrary, MyTransport, Paged } from "@/lib/types";

const errText = (e: unknown) => (e instanceof Error ? e.message : String(e));
const notify = (title: string) => (Platform.OS === "web" ? window.alert(title) : Alert.alert(title));
const rupees = (n: number) => `₹${n.toLocaleString("en-IN", { maximumFractionDigits: 2 })}`;
const hm = (t?: string | null) => {
  if (!t) return "";
  const [h, m] = t.split(":").map(Number);
  return `${((h + 11) % 12) + 1}:${String(m).padStart(2, "0")} ${h < 12 ? "am" : "pm"}`;
};
const withStudent = (path: string, studentId?: string) => (studentId ? `${path}?studentId=${studentId}` : path);

function useDate() {
  const { locale } = useI18n();
  return (iso?: string | null) => (iso ? new Date(`${iso.slice(0, 10)}T00:00:00`).toLocaleDateString(locale, { day: "numeric", month: "short" }) : "");
}

// ---------------- Library ----------------

function LoanRow({ l, onRenew }: { l: LoanView; onRenew?: () => void }) {
  const { t } = useI18n();
  const date = useDate();
  return (
    <View className="flex-row items-center gap-3 py-2.5">
      <View className="flex-1">
        <Text className="text-base font-medium text-ink dark:text-slate-100" numberOfLines={1}>{l.title}</Text>
        <Text className="text-xs text-slate-500">{l.author} · {l.accessionNumber}</Text>
        {l.daysOverdue > 0 ? <Text className="text-sm font-medium text-red-600">{l.daysOverdue} {t("overdueDays")}</Text>
          : l.returnedOn ? <Text className="text-xs text-slate-500">{date(l.issuedOn)} – {date(l.returnedOn)}{l.fine > 0 ? ` · ${rupees(l.fine)}` : ""}</Text>
          : <Text className="text-sm text-slate-600 dark:text-slate-300">{t("dueOn")} {date(l.dueOn)}</Text>}
      </View>
      {onRenew && l.canRenew && <Button title={t("renew")} variant="secondary" className="h-9 px-3" onPress={onRenew} />}
    </View>
  );
}

/** Home card: books out and the next due date. */
export function LibraryCard({ studentId }: { studentId?: string }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  const date = useDate();
  const q = useQuery({ queryKey: ["my-library", studentId ?? "me"], queryFn: () => api.get<MyLibrary>(withStudent("/library/me", studentId)), retry: false });
  if (q.isError || !q.data) return null;
  const d = q.data;
  const overdue = d.current.filter((l) => l.daysOverdue > 0).length;
  const ready = d.reservations.filter((r) => r.status === "Ready");
  return (
    <Pressable onPress={() => router.push({ pathname: "/library", params: studentId ? { studentId } : {} })} accessibilityRole="button">
      <Card title={t("library")} action={<BookOpen size={18} color={colors.muted} />}>
        {d.current.length === 0 ? <Muted>{t("noBooksOut")}</Muted> : d.current.slice(0, 2).map((l, i) => (
          <View key={l.id}>{i > 0 && <Divider />}
            <View className="flex-row items-center justify-between gap-2 py-2">
              <Text className="flex-1 text-base text-ink dark:text-slate-100" numberOfLines={1}>{l.title}</Text>
              {l.daysOverdue > 0 ? <Badge tone="amber">{`${l.daysOverdue} ${t("overdueDays")}`}</Badge> : <Text className="text-sm text-slate-500">{t("dueOn")} {date(l.dueOn)}</Text>}
            </View>
          </View>
        ))}
        <View className="mt-1 flex-row flex-wrap gap-2">
          {overdue > 0 && d.current.length > 2 && <Badge tone="amber">{`${overdue} ${t("overdueDays")}`}</Badge>}
          {ready.map((r) => <Badge key={r.id} tone="teal">{`${t("readyToCollect")}: ${r.title}`}</Badge>)}
          {d.finesDue > 0 && <Badge tone="amber">{`${t("fineDue")} ${rupees(d.finesDue)}`}</Badge>}
        </View>
      </Card>
    </Pressable>
  );
}

export function LibraryScreen() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const date = useDate();
  const qc = useQueryClient();
  const { studentId } = useLocalSearchParams<{ studentId?: string }>();
  const key = ["my-library", studentId ?? "me"];
  const q = useQuery({ queryKey: key, queryFn: () => api.get<MyLibrary>(withStudent("/library/me", studentId)) });
  const [search, setSearch] = useState("");
  const [term, setTerm] = useState("");
  useEffect(() => { const h = setTimeout(() => setTerm(search.trim()), 350); return () => clearTimeout(h); }, [search]);
  const books = useQuery({ queryKey: ["library-books", term], queryFn: () => api.get<Paged<BookListItem>>(`/library/books?search=${encodeURIComponent(term)}&pageSize=15`), enabled: term.length >= 2 });
  const refresh = () => void qc.invalidateQueries({ queryKey: key });
  const act = async (fn: () => Promise<unknown>, done: string) => { try { await fn(); refresh(); notify(done); } catch (e) { notify(errText(e)); } };
  const d = q.data;
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("library") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !d ? <Loading /> : (
        <>
          <Card title={`${t("booksOut")} (${d.current.length}/${d.limit})`}>
            {d.current.length === 0 ? <Muted>{t("noBooksOut")}</Muted> : d.current.map((l, i) => (
              <View key={l.id}>{i > 0 && <Divider />}<LoanRow l={l} onRenew={() => act(() => api.post(`/library/loans/${l.id}/renew`), t("renewed"))} /></View>
            ))}
            <Muted className="mt-2">{d.limit} {t("booksLimit")} · {d.loanDays} {t("loanPeriod")}</Muted>
          </Card>
          {d.reservations.length > 0 && (
            <Card title={t("reserved")}>
              {d.reservations.map((r, i) => (
                <View key={r.id}>{i > 0 && <Divider />}
                  <View className="flex-row items-center gap-3 py-2.5">
                    <View className="flex-1">
                      <Text className="text-base text-ink dark:text-slate-100">{r.title}</Text>
                      {r.status === "Ready" ? <Text className="text-sm font-medium text-teal-700">{t("readyToCollect")} · {t("keptUntil")} {date(r.readyUntil)}</Text>
                        : <Text className="text-sm text-slate-500">{t("waitingPosition")}{r.position}</Text>}
                    </View>
                    <Button title={t("cancel")} variant="ghost" className="h-9 px-3" onPress={() => act(() => api.del(`/library/reservations/${r.id}`), t("cancelReservation"))} />
                  </View>
                </View>
              ))}
            </Card>
          )}
          {d.fines.length > 0 && (
            <Card title={t("libraryFines")}>
              {d.fines.map((f, i) => (
                <View key={f.returnId}>{i > 0 && <Divider />}
                  <View className="flex-row items-center justify-between gap-2 py-2">
                    <View className="flex-1"><Text className="text-sm text-ink dark:text-slate-100" numberOfLines={1}>{f.title}</Text><Text className="text-xs text-slate-500">{date(f.returnedOn)}{f.daysLate ? ` · ${f.daysLate} ${t("overdueDays")}` : ""}</Text></View>
                    <Text className="text-sm font-semibold text-ink dark:text-white">{rupees(f.amount)}</Text>
                    <Badge tone={f.status === "due" ? "amber" : f.status === "on fee account" ? "blue" : "green"}>{f.status}</Badge>
                  </View>
                </View>
              ))}
            </Card>
          )}
          <Card title={t("findBook")}>
            <View className="flex-row items-center gap-2">
              <Search size={18} color={colors.muted} />
              <View className="flex-1"><Input label={t("searchBooks")} placeholder={t("searchBooks")} value={search} onChangeText={setSearch} autoCorrect={false} /></View>
            </View>
            {term.length >= 2 && (books.isError ? <ErrorView error={books.error} /> : !books.data ? <Muted className="mt-2">{t("loading")}</Muted> : books.data.items.length === 0 ? <Muted className="mt-2">—</Muted> : books.data.items.map((b, i) => (
              <View key={b.id}>{i > 0 && <Divider />}
                <View className="flex-row items-center gap-3 py-2.5">
                  <View className="flex-1">
                    <Text className="text-base text-ink dark:text-slate-100">{b.title}</Text>
                    <Text className="text-xs text-slate-500">{b.author}{b.language && b.language !== "English" ? ` · ${b.language}` : ""}</Text>
                    <Text className={`text-xs ${b.availableCopies > 0 ? "text-emerald-700" : "text-amber-700"}`}>{b.referenceOnly ? t("referenceBook") : b.availableCopies > 0 ? `${b.availableCopies} ${t("onShelf")}` : t("noneOnShelf")}</Text>
                  </View>
                  {!b.referenceOnly && b.availableCopies === 0 && !d.reservations.some((r) => r.bookId === b.id) && !d.current.some((l) => l.bookId === b.id) &&
                    <Button title={t("reserve")} variant="secondary" className="h-9 px-3" onPress={() => act(() => api.post("/library/reservations", { bookId: b.id, studentId: studentId ?? null }), t("reserved"))} />}
                </View>
              </View>
            )))}
          </Card>
          {d.history.length > 0 && (
            <Card title={t("borrowHistory")}>
              {d.history.slice(0, 10).map((l, i) => <View key={l.id}>{i > 0 && <Divider />}<LoanRow l={l} /></View>)}
            </Card>
          )}
        </>
      )}
    </Screen>
  );
}

// ---------------- Transport ----------------

const call = (n?: string | null) => n && void Linking.openURL(`tel:${n}`);
const openMap = (lat: number, lng: number) => void Linking.openURL(Platform.OS === "ios" ? `http://maps.apple.com/?ll=${lat},${lng}` : `https://www.google.com/maps/search/?api=1&query=${lat},${lng}`);

function LiveLine({ d, asOf }: { d: MyTransport; asOf: number }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  if (!d.live) return <Muted>{t("busNotTracked")}</Muted>;
  const mins = Math.max(0, Math.round((asOf - new Date(d.live.lastSeenAt).getTime()) / 60000));
  const km = d.distanceToStopMeters != null ? (d.distanceToStopMeters >= 1000 ? `${(d.distanceToStopMeters / 1000).toFixed(1)} km` : `${d.distanceToStopMeters} m`) : null;
  return (
    <View className={`flex-row items-center gap-3 rounded-xl p-3 ${d.live.stale ? "bg-slate-100 dark:bg-slate-800" : "bg-emerald-50 dark:bg-emerald-950"}`}>
      <Navigation size={20} color={d.live.stale ? colors.muted : "#059669"} />
      <View className="flex-1">
        <Text className={`text-base font-semibold ${d.live.stale ? "text-slate-600 dark:text-slate-300" : "text-emerald-800 dark:text-emerald-200"}`}>
          {d.live.stale ? `${t("busLastSeen")} · ${mins < 60 ? `${mins} min` : `${Math.round(mins / 60)} h`}` : d.etaMinutes != null ? `${t("busLive")} · ${d.etaMinutes} ${t("minutesAway")}` : t("busLive")}
        </Text>
        <Text className="text-xs text-slate-600 dark:text-slate-300">{d.live.nearestStop ? `${t("nearStop")} ${d.live.nearestStop}` : ""}{km ? ` · ${km} ${t("away")}` : ""}</Text>
      </View>
      <Pressable onPress={() => openMap(Number(d.live!.latitude), Number(d.live!.longitude))} accessibilityRole="link" accessibilityLabel={t("openMap")} hitSlop={8}><MapPin size={20} color={colors.primary} /></Pressable>
    </View>
  );
}

/** Home card: route, stop and times, and the bus's live status. */
export function TransportCard({ studentId }: { studentId?: string }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  const q = useQuery({ queryKey: ["my-transport", studentId ?? "me"], queryFn: () => api.get<MyTransport>(withStudent("/transport/me", studentId)), refetchInterval: 30_000, retry: false });
  const d = q.data;
  if (q.isError || !d || !d.uses) return null;
  return (
    <Pressable onPress={() => router.push({ pathname: "/transport", params: studentId ? { studentId } : {} })} accessibilityRole="button">
      <Card title={t("schoolBus")} action={<Bus size={18} color={colors.muted} />}>
        <Text className="text-base font-semibold text-ink dark:text-white">{d.stop}</Text>
        <Muted>{d.route}</Muted>
        <View className="my-2 flex-row gap-4">
          {d.direction !== "Drop" && <Text className="text-sm text-ink dark:text-slate-100">{t("pickup")} <Text className="font-semibold">{hm(d.pickupTime)}</Text></Text>}
          {d.direction !== "Pickup" && <Text className="text-sm text-ink dark:text-slate-100">{t("drop")} <Text className="font-semibold">{hm(d.dropTime)}</Text></Text>}
        </View>
        <LiveLine d={d} asOf={q.dataUpdatedAt} />
      </Card>
    </Pressable>
  );
}

export function TransportScreen() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const date = useDate();
  const { studentId } = useLocalSearchParams<{ studentId?: string }>();
  const q = useQuery({ queryKey: ["my-transport", studentId ?? "me"], queryFn: () => api.get<MyTransport>(withStudent("/transport/me", studentId)), refetchInterval: 15_000 });
  const d = q.data;
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("transport") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !d ? <Loading /> : !d.uses ? <Empty title={t("noTransport")} /> : (
        <>
          <Card>
            <Text className="text-xs uppercase tracking-wide text-slate-500">{t("yourStop")}</Text>
            <Text className="text-xl font-bold text-ink dark:text-white">{d.stop}</Text>
            {!!d.landmark && <Muted>{d.landmark}</Muted>}
            <View className="mt-3 flex-row gap-3">
              {d.direction !== "Drop" && <View className="flex-1 rounded-xl bg-primary-50 p-3 dark:bg-primary-700/30"><Text className="text-xs text-slate-500">{t("pickup")}</Text><Text className="text-lg font-bold text-primary-700 dark:text-primary-100">{hm(d.pickupTime)}</Text></View>}
              {d.direction !== "Pickup" && <View className="flex-1 rounded-xl bg-secondary-50 p-3 dark:bg-teal-900/40"><Text className="text-xs text-slate-500">{t("drop")}</Text><Text className="text-lg font-bold text-secondary-700 dark:text-teal-200">{hm(d.dropTime)}</Text></View>}
            </View>
            <Muted className="mt-2">{d.route} · {t(`direction_${d.direction}` as TKey)}</Muted>
            <Muted>{t("vehicle")}: {d.vehicle} · {t("monthlyFee")} {rupees(d.monthlyFee ?? 0)} · {t("fromDateLabel")} {date(d.fromDate)}</Muted>
          </Card>
          <LiveLine d={d} asOf={q.dataUpdatedAt} />
          <Card>
            {[{ role: t("driver"), name: d.driver, mobile: d.driverMobile }, { role: t("attendant"), name: d.attendant, mobile: d.attendantMobile }].filter((c) => c.name).map((c, i) => (
              <View key={c.role}>{i > 0 && <Divider />}
                <View className="flex-row items-center gap-3 py-2.5">
                  <View className="flex-1"><Text className="text-xs text-slate-500">{c.role}</Text><Text className="text-base text-ink dark:text-slate-100">{c.name}</Text></View>
                  {!!c.mobile && <Pressable onPress={() => call(c.mobile)} accessibilityRole="button" accessibilityLabel={`${t("call")} ${c.name}`}
                    className="flex-row items-center gap-1.5 rounded-full bg-emerald-600 px-3.5 py-2"><Phone size={16} color="#fff" /><Text className="text-sm font-semibold text-white">{t("call")}</Text></Pressable>}
                </View>
              </View>
            ))}
          </Card>
          <Card title={t("allStops")}>
            {d.stops.map((s, i) => {
              const mine = s.id === d.myStopId;
              const busHere = d.live && !d.live.stale && d.live.nearestStopIndex === i;
              return (
                <View key={s.id} className="flex-row items-center gap-3 py-2">
                  <View className={`h-7 w-7 items-center justify-center rounded-full ${mine ? "bg-primary-600" : "bg-slate-200 dark:bg-slate-700"}`}>
                    {busHere ? <Bus size={14} color={mine ? "#fff" : colors.text} /> : <Text className={`text-xs font-bold ${mine ? "text-white" : "text-slate-600 dark:text-slate-300"}`}>{s.sequence}</Text>}
                  </View>
                  <Text className={`flex-1 text-base ${mine ? "font-bold text-primary-700 dark:text-primary-100" : "text-ink dark:text-slate-100"}`}>{s.name}</Text>
                  <Text className="text-xs text-slate-500">{hm(s.pickupTime)} · {hm(s.dropTime)}</Text>
                </View>
              );
            })}
          </Card>
        </>
      )}
    </Screen>
  );
}
