import { useQuery, useQueryClient } from "@tanstack/react-query";
import { router, Stack, useLocalSearchParams } from "expo-router";
import { Bell, CalendarClock, CheckCircle2, FileText, Image as ImageIcon, Megaphone, MessageSquare, Paperclip, Send } from "lucide-react-native";
import { useEffect, useRef, useState } from "react";
import { Alert, KeyboardAvoidingView, Platform, Pressable, ScrollView, Text, TextInput, View } from "react-native";
import { Badge, Button, Card, Divider, Empty, ErrorView, Input, Loading, Muted, Row, Screen } from "@/components/ui";
import { api, upload } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { appendFile, openAuthorized, pickImage, pickPdf, type Picked } from "@/lib/files";
import { useI18n, type TKey } from "@/lib/i18n";
import { routeFor } from "@/lib/push";
import { useTheme } from "@/lib/theme";
import type { AttachmentView, ContactView, InboxItem, InboxSummary, MeetingView, MyNotice, Paged, ThreadListItem, ThreadView } from "@/lib/types";

const errText = (e: unknown) => (e instanceof Error ? e.message : String(e));
const notify = (title: string, body?: string) => (Platform.OS === "web" ? window.alert(body ? `${title}\n${body}` : title) : Alert.alert(title, body));

function useWhen() {
  const { locale } = useI18n();
  return {
    dateTime: (iso: string) => new Date(iso).toLocaleString(locale, { day: "numeric", month: "short", hour: "numeric", minute: "2-digit" }),
    ago: (iso: string) => {
      const mins = Math.round((Date.now() - new Date(iso).getTime()) / 60000);
      if (mins < 1) return "•";
      if (mins < 60) return `${mins}m`;
      const h = Math.round(mins / 60);
      if (h < 24) return `${h}h`;
      return new Date(iso).toLocaleDateString(locale, { day: "numeric", month: "short" });
    },
  };
}

/** "15-12-2026 16:00" → ISO, or null. */
export function parseLocal(s: string): string | null {
  const m = s.trim().match(/^(\d{1,2})[-/.](\d{1,2})[-/.](\d{4})\s+(\d{1,2}):(\d{2})$/);
  if (!m) return null;
  const d = new Date(Number(m[3]), Number(m[2]) - 1, Number(m[1]), Number(m[4]), Number(m[5]));
  return isNaN(d.getTime()) ? null : d.toISOString();
}
const fmtLocal = (iso: string) => { const d = new Date(iso); const p = (n: number) => String(n).padStart(2, "0"); return `${p(d.getDate())}-${p(d.getMonth() + 1)}-${d.getFullYear()} ${p(d.getHours())}:${p(d.getMinutes())}`; };

export const useInboxSummary = () => useQuery({ queryKey: ["inbox", "summary"], queryFn: () => api.get<InboxSummary>("/inbox/summary"), refetchInterval: 60_000 });

const openFile = (f: AttachmentView) => openAuthorized(`/files/${f.fileId}`, `${f.fileId}-${f.fileName}`, f.contentType, f.fileName).catch((e) => notify(errText(e)));

function Attachments({ files }: { files: AttachmentView[] }) {
  const { colors } = useTheme();
  if (files.length === 0) return null;
  return (
    <View className="mt-3 gap-2">
      {files.map((f) => (
        <Pressable key={f.fileId} onPress={() => void openFile(f)} accessibilityRole="button" className="flex-row items-center gap-2 rounded-xl border border-slate-200 px-3 py-2.5 dark:border-slate-700">
          <FileText size={18} color={colors.primary} /><Text className="flex-1 text-sm text-primary-700 dark:text-primary-100" numberOfLines={1}>{f.fileName}</Text>
          <Text className="text-xs text-slate-500">{Math.ceil(f.sizeBytes / 1024)} KB</Text>
        </Pressable>
      ))}
    </View>
  );
}

// ---------------- Header bell ----------------

export function BellButton() {
  const { colors } = useTheme();
  const { t } = useI18n();
  const q = useInboxSummary();
  const n = q.data?.notifications ?? 0;
  return (
    <Pressable onPress={() => router.push("/inbox")} accessibilityRole="button" accessibilityLabel={`${t("inbox")}${n ? ` (${n})` : ""}`} className="mr-3 p-1.5" hitSlop={8}>
      <Bell size={22} color={colors.text} />
      {n > 0 && <View className="absolute right-0 top-0 h-4 min-w-4 items-center justify-center rounded-full bg-red-600 px-1"><Text className="text-[10px] font-bold text-white">{n > 99 ? "99+" : n}</Text></View>}
    </Pressable>
  );
}

// ---------------- Home card ----------------

/** On every home screen: latest notices and quick links to messages and meetings. */
export function CommunicationCard() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const { activeRole } = useAuth();
  const when = useWhen();
  const summary = useInboxSummary();
  const notices = useQuery({ queryKey: ["notices", "home"], queryFn: () => api.get<Paged<MyNotice>>("/notices?pageSize=3") });
  const s = summary.data;
  const talks = activeRole !== "Student";
  return (
    <Card title={t("schoolUpdates")} action={<Pressable onPress={() => router.push("/notices")} accessibilityRole="link"><Text className="text-sm text-primary-700 dark:text-primary-100">{t("notices")}</Text></Pressable>}>
      {notices.isError ? <ErrorView error={notices.error} onRetry={() => void notices.refetch()} /> : !notices.data ? <Muted>{t("loading")}</Muted> : notices.data.items.length === 0 ? <Muted>{t("noNotices")}</Muted> : (
        notices.data.items.map((n, i) => (
          <View key={n.id}>
            {i > 0 && <Divider />}
            <Pressable onPress={() => router.push({ pathname: "/notices/[id]", params: { id: n.id } })} accessibilityRole="button" className="flex-row items-start gap-3 py-2.5">
              <Megaphone size={18} color={n.readAt ? colors.muted : colors.primary} />
              <View className="flex-1">
                <Text className={`text-base text-ink dark:text-slate-100 ${n.readAt ? "" : "font-semibold"}`} numberOfLines={1}>{n.title}</Text>
                <Text className="text-xs text-slate-500">{n.author} · {when.ago(n.publishedAt)}</Text>
              </View>
              {n.requiresAcknowledgement && !n.acknowledgedAt && <Badge tone="amber">{t("pleaseAcknowledge")}</Badge>}
            </Pressable>
          </View>
        ))
      )}
      {talks && (
        <View className="mt-3 flex-row gap-2">
          <Pressable onPress={() => router.push("/messages")} accessibilityRole="button" className="flex-1 flex-row items-center gap-2 rounded-xl bg-primary-50 px-3 py-3 dark:bg-primary-700/30">
            <MessageSquare size={18} color={colors.primary} />
            <Text className="flex-1 text-sm font-medium text-primary-700 dark:text-primary-100">{t("messages")}</Text>
            {!!s?.messages && <View className="h-5 min-w-5 items-center justify-center rounded-full bg-primary-600 px-1"><Text className="text-[11px] font-bold text-white">{s.messages}</Text></View>}
          </Pressable>
          <Pressable onPress={() => router.push("/meetings")} accessibilityRole="button" className="flex-1 flex-row items-center gap-2 rounded-xl bg-secondary-50 px-3 py-3 dark:bg-teal-900/40">
            <CalendarClock size={18} color={colors.secondary ?? colors.primary} />
            <Text className="flex-1 text-sm font-medium text-secondary-700 dark:text-teal-200">{t("meetings")}</Text>
            {!!s?.meetingsAwaiting && <View className="h-5 min-w-5 items-center justify-center rounded-full bg-amber-500 px-1"><Text className="text-[11px] font-bold text-white">{s.meetingsAwaiting}</Text></View>}
          </Pressable>
        </View>
      )}
    </Card>
  );
}

// ---------------- Inbox ----------------

export function InboxScreen() {
  const { t } = useI18n();
  const qc = useQueryClient();
  const when = useWhen();
  const q = useQuery({ queryKey: ["inbox", "list"], queryFn: () => api.get<Paged<InboxItem>>("/inbox?pageSize=50") });
  const refresh = () => qc.invalidateQueries({ queryKey: ["inbox"] });
  const open = async (i: InboxItem) => {
    if (!i.readAt) { await api.post(`/inbox/${i.id}/read`).catch(() => undefined); void refresh(); }
    router.push(routeFor(i.type, i.dataJson) as never);
  };
  const unread = q.data?.items.some((i) => !i.readAt);
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("inbox"), headerRight: () => unread ? <Pressable onPress={async () => { await api.post("/inbox/read-all"); void refresh(); }} className="px-2"><Text className="text-sm text-primary-700 dark:text-primary-100">{t("markAllRead")}</Text></Pressable> : null }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : q.data.items.length === 0 ? <Empty title={t("noNotifications")} /> : (
        <Card>
          {q.data.items.map((i, idx) => (
            <View key={i.id}>
              {idx > 0 && <Divider />}
              <Pressable onPress={() => void open(i)} accessibilityRole="button" className="flex-row gap-3 py-3">
                <View className={`mt-2 h-2 w-2 rounded-full ${i.readAt ? "bg-transparent" : "bg-primary-600"}`} />
                <View className="flex-1">
                  <Text className={`text-base text-ink dark:text-slate-100 ${i.readAt ? "" : "font-semibold"}`}>{i.title}</Text>
                  <Text className="text-sm text-slate-500" numberOfLines={2}>{i.body}</Text>
                </View>
                <Text className="text-xs text-slate-400">{when.ago(i.createdAt)}</Text>
              </Pressable>
            </View>
          ))}
        </Card>
      )}
    </Screen>
  );
}

// ---------------- Notices ----------------

export function NoticesScreen() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const when = useWhen();
  const q = useQuery({ queryKey: ["notices", "all"], queryFn: () => api.get<Paged<MyNotice>>("/notices?pageSize=50") });
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("notices") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : q.data.items.length === 0 ? <Empty title={t("noNotices")} /> : (
        q.data.items.map((n) => (
          <Pressable key={n.id} onPress={() => router.push({ pathname: "/notices/[id]", params: { id: n.id } })} accessibilityRole="button"
            className="rounded-2xl border border-slate-200 bg-white p-4 active:opacity-80 dark:border-slate-800 dark:bg-slate-900">
            <View className="flex-row items-start gap-3">
              <Megaphone size={20} color={n.readAt ? colors.muted : colors.primary} />
              <View className="flex-1 gap-1">
                <Text className={`text-base text-ink dark:text-slate-100 ${n.readAt ? "" : "font-bold"}`}>{n.title}</Text>
                <Text className="text-sm text-slate-500" numberOfLines={2}>{n.body}</Text>
                <Text className="text-xs text-slate-400">{n.author} · {when.dateTime(n.publishedAt)}{n.forStudent ? ` · ${n.forStudent}` : ""}{n.attachments.length ? ` · 📎 ${n.attachments.length}` : ""}</Text>
                <View className="mt-1 flex-row flex-wrap gap-1.5">
                  {n.isCircular && <Badge tone="blue">{t("circular")}</Badge>}
                  {n.isUrgent && <Badge tone="amber">{t("urgent")}</Badge>}
                  {n.requiresAcknowledgement && (n.acknowledgedAt ? <Badge tone="green">{t("acknowledged")}</Badge> : <Badge tone="amber">{t("pleaseAcknowledge")}</Badge>)}
                </View>
              </View>
            </View>
          </Pressable>
        ))
      )}
    </Screen>
  );
}

export function NoticeScreen() {
  const { t } = useI18n();
  const qc = useQueryClient();
  const when = useWhen();
  const { id } = useLocalSearchParams<{ id: string }>();
  const q = useQuery({ queryKey: ["notice", id], queryFn: () => api.post<MyNotice>(`/notices/${id}/open`) });
  const [busy, setBusy] = useState(false);
  useEffect(() => { if (q.data) { void qc.invalidateQueries({ queryKey: ["inbox"] }); void qc.invalidateQueries({ queryKey: ["notices"] }); } }, [q.data, qc]);
  const n = q.data;
  return (
    <Screen>
      <Stack.Screen options={{ title: n?.isCircular ? t("circular") : t("notices") }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !n ? <Loading /> : (
        <Card>
          <View className="mb-2 flex-row flex-wrap gap-1.5">{n.isCircular && <Badge tone="blue">{t("circular")}</Badge>}{n.isUrgent && <Badge tone="amber">{t("urgent")}</Badge>}</View>
          <Text className="text-xl font-bold text-ink dark:text-white">{n.title}</Text>
          <Muted className="mt-1">{n.author} · {when.dateTime(n.publishedAt)}{n.forStudent ? ` · ${t("aboutChild")}: ${n.forStudent}` : ""}</Muted>
          <Text className="mt-4 text-base leading-6 text-ink dark:text-slate-100">{n.body}</Text>
          <Attachments files={n.attachments} />
          {n.requiresAcknowledgement && (
            <View className="mt-5">
              {n.acknowledgedAt ? <Badge tone="green">{`${t("acknowledged")} · ${when.dateTime(n.acknowledgedAt)}`}</Badge> : (
                <Button title={t("acknowledge")} loading={busy} icon={<CheckCircle2 size={18} color="#fff" />} onPress={async () => {
                  setBusy(true);
                  try { qc.setQueryData(["notice", id], await api.post<MyNotice>(`/notices/${id}/acknowledge`)); void qc.invalidateQueries({ queryKey: ["notices"] }); }
                  catch (e) { notify(errText(e)); } finally { setBusy(false); }
                }} />
              )}
            </View>
          )}
        </Card>
      )}
    </Screen>
  );
}

// ---------------- Messages ----------------

export function ThreadsScreen() {
  const { t } = useI18n();
  const when = useWhen();
  const q = useQuery({ queryKey: ["threads"], queryFn: () => api.get<Paged<ThreadListItem>>("/messages/threads?pageSize=50"), refetchInterval: 30_000 });
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("messages"), headerRight: () => <Pressable onPress={() => router.push("/messages/new")} className="px-2"><Text className="text-sm font-semibold text-primary-700 dark:text-primary-100">{t("newMessage")}</Text></Pressable> }} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : q.data.items.length === 0 ? (
        <View className="gap-3"><Empty title={t("noThreads")} /><Button title={t("newMessage")} onPress={() => router.push("/messages/new")} /></View>
      ) : (
        <Card>
          {q.data.items.map((th, i) => (
            <View key={th.id}>
              {i > 0 && <Divider />}
              <Pressable onPress={() => router.push({ pathname: "/messages/[id]", params: { id: th.id } })} accessibilityRole="button" className="gap-0.5 py-3">
                <View className="flex-row items-center gap-2">
                  <Text className={`flex-1 text-base text-ink dark:text-slate-100 ${th.unread ? "font-bold" : "font-medium"}`} numberOfLines={1}>{th.otherName}</Text>
                  <Text className="text-xs text-slate-400">{when.ago(th.lastMessageAt)}</Text>
                </View>
                <Text className="text-sm text-slate-700 dark:text-slate-300" numberOfLines={1}>{th.subject}{th.student ? ` · ${th.student}` : ""}</Text>
                <View className="flex-row items-center gap-2">
                  <Text className="flex-1 text-sm text-slate-500" numberOfLines={1}>{th.lastMessagePreview}</Text>
                  {th.isResolved && <Badge tone="green">{t("resolved")}</Badge>}
                  {th.unread > 0 && <View className="h-5 min-w-5 items-center justify-center rounded-full bg-primary-600 px-1"><Text className="text-[11px] font-bold text-white">{th.unread}</Text></View>}
                </View>
              </Pressable>
            </View>
          ))}
        </Card>
      )}
    </Screen>
  );
}

export function ThreadScreen() {
  const { t } = useI18n();
  const { colors } = useTheme();
  const qc = useQueryClient();
  const when = useWhen();
  const { id } = useLocalSearchParams<{ id: string }>();
  const q = useQuery({ queryKey: ["thread", id], queryFn: () => api.get<ThreadView>(`/messages/threads/${id}`), refetchInterval: 15_000 });
  const [text, setText] = useState("");
  const [file, setFile] = useState<Picked | null>(null);
  const [busy, setBusy] = useState(false);
  const scroll = useRef<React.ComponentRef<typeof ScrollView>>(null);
  const count = q.data?.messages.length ?? 0;
  useEffect(() => { void qc.invalidateQueries({ queryKey: ["threads"] }); void qc.invalidateQueries({ queryKey: ["inbox"] }); }, [count, qc]);
  const th = q.data;
  const send = async () => {
    setBusy(true);
    try {
      let next: ThreadView;
      if (file) { const f = new FormData(); f.append("body", text); appendFile(f, "file", file); next = await upload<ThreadView>(`/messages/threads/${id}/messages/file`, f); }
      else next = await api.post<ThreadView>(`/messages/threads/${id}/messages`, { body: text });
      qc.setQueryData(["thread", id], next); setText(""); setFile(null);
    } catch (e) { notify(errText(e)); } finally { setBusy(false); }
  };
  const pick = () => {
    const choose = async (photo: boolean) => { const p = photo ? await pickImage(false) : await pickPdf(); if (p) setFile(p); };
    if (Platform.OS === "web") { void choose(false); return; }
    Alert.alert(t("attach"), undefined, [{ text: t("photo"), onPress: () => void choose(true) }, { text: t("pdf"), onPress: () => void choose(false) }, { text: t("cancel"), style: "cancel" }]);
  };

  if (q.isError) return <Screen><ErrorView error={q.error} onRetry={() => void q.refetch()} /></Screen>;
  if (!th) return <Loading />;
  return (
    <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : undefined} keyboardVerticalOffset={90} className="flex-1 bg-canvas dark:bg-slate-950">
      <Stack.Screen options={{ title: th.otherName, headerRight: th.canResolve ? () => (
        <Pressable className="px-2" onPress={async () => { try { qc.setQueryData(["thread", id], await api.post<ThreadView>(`/messages/threads/${id}/resolve?resolved=${!th.isResolved}`)); } catch (e) { notify(errText(e)); } }}>
          <Text className="text-sm font-semibold text-primary-700 dark:text-primary-100">{th.isResolved ? t("reopen") : t("markResolved")}</Text>
        </Pressable>) : undefined }} />
      <ScrollView ref={scroll} className="flex-1" contentContainerClassName="gap-3 p-4" onContentSizeChange={() => scroll.current?.scrollToEnd({ animated: false })}>
        <View className="mb-1 items-center">
          <Text className="text-base font-semibold text-ink dark:text-slate-100">{th.subject}</Text>
          <Muted>{th.otherRole}{th.student ? ` · ${th.student}` : ""} · {t(`cat_${th.category}` as TKey)}</Muted>
        </View>
        {th.messages.map((m) => (
          <View key={m.id} className={`max-w-[85%] rounded-2xl px-3.5 py-2.5 ${m.mine ? "self-end rounded-br-sm bg-primary-600" : "self-start rounded-bl-sm bg-white dark:bg-slate-800"}`}>
            {!m.mine && <Text className="mb-0.5 text-xs font-medium text-slate-500">{m.senderName}</Text>}
            {!!m.body && <Text className={`text-base ${m.mine ? "text-white" : "text-ink dark:text-slate-100"}`}>{m.body}</Text>}
            {m.attachment && (
              <Pressable onPress={() => void openFile(m.attachment!)} className="mt-1.5 flex-row items-center gap-1.5" accessibilityRole="button">
                {m.attachment.contentType.startsWith("image/") ? <ImageIcon size={16} color={m.mine ? "#fff" : colors.primary} /> : <FileText size={16} color={m.mine ? "#fff" : colors.primary} />}
                <Text className={`text-sm underline ${m.mine ? "text-white" : "text-primary-700 dark:text-primary-100"}`} numberOfLines={1}>{m.attachment.fileName}</Text>
              </Pressable>
            )}
            <Text className={`mt-1 text-[11px] ${m.mine ? "text-primary-100" : "text-slate-400"}`}>{when.dateTime(m.sentAt)}{m.mine && m.readAt ? ` · ${t("seen")}` : ""}</Text>
          </View>
        ))}
        {th.isResolved && <Text className="text-center text-xs text-slate-500">{t("resolved")} · {th.resolvedBy}</Text>}
      </ScrollView>
      <View className="border-t border-slate-200 bg-white p-3 dark:border-slate-800 dark:bg-slate-900">
        {file && <View className="mb-2 flex-row items-center gap-2"><Paperclip size={14} color={colors.muted} /><Text className="flex-1 text-xs text-slate-600" numberOfLines={1}>{file.name}</Text>
          <Pressable onPress={() => setFile(null)}><Text className="text-xs text-red-600">✕</Text></Pressable></View>}
        <View className="flex-row items-end gap-2">
          <Pressable onPress={pick} accessibilityRole="button" accessibilityLabel={t("attach")} className="h-11 w-11 items-center justify-center rounded-full bg-slate-100 dark:bg-slate-800"><Paperclip size={20} color={colors.text} /></Pressable>
          <TextInput value={text} onChangeText={setText} placeholder={t("replyPlaceholder")} placeholderTextColor={colors.muted} multiline maxLength={4000} accessibilityLabel={t("replyPlaceholder")}
            className="max-h-32 min-h-11 flex-1 rounded-2xl border border-slate-300 bg-white px-4 py-2.5 text-base text-ink dark:border-slate-700 dark:bg-slate-900 dark:text-slate-100" />
          <Pressable onPress={() => void send()} disabled={busy || (!text.trim() && !file)} accessibilityRole="button" accessibilityLabel={t("send")}
            className={`h-11 w-11 items-center justify-center rounded-full bg-primary-600 ${busy || (!text.trim() && !file) ? "opacity-40" : ""}`}><Send size={18} color="#fff" /></Pressable>
        </View>
      </View>
    </KeyboardAvoidingView>
  );
}

function ContactPicker({ onPick, staffOnly, parentsOnly }: { onPick: (c: ContactView) => void; staffOnly?: boolean; parentsOnly?: boolean }) {
  const { t } = useI18n();
  const [search, setSearch] = useState("");
  const [term, setTerm] = useState("");
  useEffect(() => { const h = setTimeout(() => setTerm(search), 300); return () => clearTimeout(h); }, [search]);
  const q = useQuery({ queryKey: ["contacts", term], queryFn: () => api.get<ContactView[]>(`/messages/contacts${term ? `?search=${encodeURIComponent(term)}` : ""}`) });
  const list = (q.data ?? []).filter((c) => (!staffOnly || c.isStaff) && (!parentsOnly || (!c.isStaff && c.parentId)));
  const hasStaff = (q.data ?? []).some((c) => c.isStaff);
  return (
    <View className="gap-3">
      {!hasStaff && <Input label={t("searchParents")} value={search} onChangeText={setSearch} autoCorrect={false} />}
      {q.isError ? <ErrorView error={q.error} /> : !q.data ? <Muted>{t("loading")}</Muted> : list.length === 0 ? <Empty title={t("noContacts")} /> : (
        <Card>
          {list.map((c, i) => (
            <View key={`${c.userId}-${c.studentId}`}>{i > 0 && <Divider />}
              <Row title={c.name} subtitle={[c.role, c.student && !c.role.includes(c.student) ? c.student : null, c.detail].filter(Boolean).join(" · ")} onPress={() => onPick(c)} />
            </View>
          ))}
        </Card>
      )}
    </View>
  );
}

export function NewThreadScreen() {
  const { t } = useI18n();
  const [to, setTo] = useState<ContactView>();
  const [subject, setSubject] = useState("");
  const [category, setCategory] = useState("General");
  const [body, setBody] = useState("");
  const [busy, setBusy] = useState(false);
  return (
    <Screen>
      <Stack.Screen options={{ title: t("newMessage") }} />
      {!to ? <><Muted>{t("writeTo")}</Muted><ContactPicker onPick={setTo} /></> : (
        <Card>
          <Row title={to.name} subtitle={[to.role, to.detail].filter(Boolean).join(" · ")} right={<Pressable onPress={() => setTo(undefined)}><Text className="text-sm text-primary-700">✕</Text></Pressable>} />
          <View className="mt-2 gap-4">
            <Input label={t("subject")} value={subject} onChangeText={setSubject} maxLength={150} />
            <View className="gap-1.5">
              <Text className="text-sm font-medium text-slate-700 dark:text-slate-300">{t("typeLabel")}</Text>
              <View className="flex-row gap-2">{["General", "Request", "Complaint"].map((c) => (
                <Pressable key={c} onPress={() => setCategory(c)} accessibilityRole="radio" accessibilityState={{ selected: category === c }}
                  className={`rounded-full border px-3.5 py-1.5 ${category === c ? "border-primary-600 bg-primary-50 dark:bg-primary-700/30" : "border-slate-300 dark:border-slate-700"}`}>
                  <Text className={`text-sm ${category === c ? "text-primary-700 dark:text-primary-100" : "text-slate-600 dark:text-slate-300"}`}>{t(`cat_${c}` as TKey)}</Text></Pressable>))}</View>
            </View>
            <Input label={t("messageLabel")} value={body} onChangeText={setBody} multiline maxLength={4000} className="h-36 py-3" textAlignVertical="top" />
            <Button title={t("send")} loading={busy} disabled={!subject.trim() || !body.trim()} icon={<Send size={18} color="#fff" />} onPress={async () => {
              setBusy(true);
              try { const th = await api.post<ThreadView>("/messages/threads", { toUserId: to.userId, studentId: to.studentId, subject, category, body }); router.replace({ pathname: "/messages/[id]", params: { id: th.id } }); }
              catch (e) { notify(errText(e)); } finally { setBusy(false); }
            }} />
          </View>
        </Card>
      )}
    </Screen>
  );
}

// ---------------- Meetings ----------------

type Act = "confirm" | "propose" | "decline" | "cancel" | "complete";

function MeetingItem({ m, onDone }: { m: MeetingView; onDone: () => void }) {
  const { t } = useI18n();
  const when = useWhen();
  const [act, setAct] = useState<Act>();
  const [note, setNote] = useState("");
  const [time, setTime] = useState(fmtLocal(m.scheduledAt));
  const [busy, setBusy] = useState(false);
  const tone = m.status === "Confirmed" ? "blue" : m.status === "Requested" ? "amber" : m.status === "Done" ? "green" : "slate";
  const run = async (a: Act) => {
    const iso = a === "propose" ? parseLocal(time) : null;
    if (a === "propose" && !iso) { notify(t("invalidDate")); return; }
    setBusy(true);
    try {
      if (a === "complete") await api.post(`/meetings/${m.id}/complete`, { notes: note });
      else await api.post(`/meetings/${m.id}/respond`, { action: a, newTime: iso, note: note || null });
      setAct(undefined); setNote(""); onDone();
    } catch (e) { notify(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <View className="flex-row items-start justify-between gap-2">
        <View className="flex-1">
          <Text className="text-base font-semibold text-ink dark:text-white">{when.dateTime(m.scheduledAt)} · {m.durationMinutes} {t("minutes")}</Text>
          <Muted>{m.parent} {t("withTeacher")} {m.teacher} · {m.student}{m.classLabel ? ` (${m.classLabel})` : ""}</Muted>
          <Muted>{t(`mode_${m.mode}` as TKey)}</Muted>
        </View>
        <View className="items-end gap-1"><Badge tone={tone}>{t(`mtg_${m.status}` as TKey)}</Badge>{m.awaitingMe && <Badge tone="amber">{t("yourReply")}</Badge>}</View>
      </View>
      {!!m.agenda && <Text className="mt-2 text-sm text-ink dark:text-slate-100">{m.agenda}</Text>}
      {!!m.response && <Text className="mt-1 text-sm italic text-slate-500">“{m.response}”</Text>}
      {!!m.notes && <View className="mt-2 rounded-xl bg-slate-50 p-3 dark:bg-slate-800"><Text className="text-xs font-medium text-slate-500">{t("meetingNotes")}</Text><Text className="text-sm text-ink dark:text-slate-100">{m.notes}</Text></View>}
      {!act && (m.awaitingMe || m.canComplete || m.canCancel) && (
        <View className="mt-3 flex-row flex-wrap gap-2">
          {m.awaitingMe && <><Button title={t("confirm")} className="h-10 flex-1" loading={busy} onPress={() => void run("confirm")} />
            <Button title={t("otherTime")} variant="secondary" className="h-10 flex-1" onPress={() => setAct("propose")} />
            <Button title={t("decline")} variant="ghost" className="h-10" onPress={() => setAct("decline")} /></>}
          {m.canComplete && <Button title={t("addNotes")} className="h-10 flex-1" onPress={() => setAct("complete")} />}
          {m.canCancel && !m.awaitingMe && <Button title={t("cancelMeeting")} variant="ghost" className="h-10" onPress={() => setAct("cancel")} />}
        </View>
      )}
      {act && (
        <View className="mt-3 gap-3">
          {act === "propose" && <Input label={t("newTime")} value={time} onChangeText={setTime} keyboardType="numbers-and-punctuation" />}
          <Input label={act === "complete" ? t("meetingNotes") : t("reason")} value={note} onChangeText={setNote} multiline className="h-24 py-3" textAlignVertical="top" maxLength={act === "complete" ? 2000 : 300} />
          <View className="flex-row gap-2">
            <Button title={t("cancel")} variant="secondary" className="h-10 flex-1" onPress={() => setAct(undefined)} />
            <Button title={act === "complete" ? t("addNotes") : act === "propose" ? t("otherTime") : act === "decline" ? t("decline") : t("cancelMeeting")} className="h-10 flex-1"
              variant={act === "decline" || act === "cancel" ? "danger" : "primary"} loading={busy} disabled={(act === "complete" || act === "cancel") && !note.trim()} onPress={() => void run(act)} />
          </View>
        </View>
      )}
    </Card>
  );
}

export function MeetingsScreen() {
  const { t } = useI18n();
  const qc = useQueryClient();
  const [upcoming, setUpcoming] = useState(true);
  const q = useQuery({ queryKey: ["meetings", upcoming], queryFn: () => api.get<MeetingView[]>(`/meetings?upcoming=${upcoming}`) });
  const done = () => { void qc.invalidateQueries({ queryKey: ["meetings"] }); void qc.invalidateQueries({ queryKey: ["inbox"] }); };
  return (
    <Screen refreshing={q.isRefetching} onRefresh={() => void q.refetch()}>
      <Stack.Screen options={{ title: t("meetings") }} />
      <View className="flex-row rounded-xl bg-slate-100 p-1 dark:bg-slate-800">
        {[true, false].map((u) => (
          <Pressable key={String(u)} onPress={() => setUpcoming(u)} accessibilityRole="tab" accessibilityState={{ selected: upcoming === u }}
            className={`flex-1 items-center rounded-lg py-2 ${upcoming === u ? "bg-white dark:bg-slate-900" : ""}`}>
            <Text className={`text-sm ${upcoming === u ? "font-semibold text-ink dark:text-white" : "text-slate-500"}`}>{u ? t("upcomingMeetings") : t("pastMeetings")}</Text>
          </Pressable>
        ))}
      </View>
      <Button title={t("requestMeeting")} variant="secondary" icon={<CalendarClock size={18} color="#2563EB" />} onPress={() => router.push("/meetings/new")} />
      {q.isError ? <ErrorView error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? <Loading /> : q.data.length === 0 ? <Empty title={t("noMeetings")} /> : (
        q.data.map((m) => <MeetingItem key={m.id} m={m} onDone={done} />)
      )}
    </Screen>
  );
}

export function NewMeetingScreen() {
  const { t } = useI18n();
  const qc = useQueryClient();
  const { activeRole } = useAuth();
  const asParent = activeRole === "Parent";
  const [who, setWho] = useState<ContactView>();
  const tomorrow = new Date(); tomorrow.setDate(tomorrow.getDate() + 1); tomorrow.setHours(14, 0, 0, 0);
  const [time, setTime] = useState(fmtLocal(tomorrow.toISOString()));
  const [mode, setMode] = useState("InPerson");
  const [minutes, setMinutes] = useState(15);
  const [agenda, setAgenda] = useState("");
  const [busy, setBusy] = useState(false);
  return (
    <Screen>
      <Stack.Screen options={{ title: t("requestMeeting") }} />
      {!who ? <><Muted>{asParent ? t("chooseTeacher") : t("chooseParent")}</Muted><ContactPicker staffOnly={asParent} parentsOnly={!asParent} onPick={(c) => asParent && !c.teacherId ? notify(t("chooseTeacher")) : setWho(c)} /></> : (
        <Card>
          <Row title={who.name} subtitle={[who.role, who.student, who.detail].filter(Boolean).join(" · ")} right={<Pressable onPress={() => setWho(undefined)}><Text className="text-sm text-primary-700">✕</Text></Pressable>} />
          <View className="mt-2 gap-4">
            <Input label={t("when")} value={time} onChangeText={setTime} keyboardType="numbers-and-punctuation" />
            <View className="gap-1.5"><Text className="text-sm font-medium text-slate-700 dark:text-slate-300">{t("mode")}</Text>
              <View className="flex-row flex-wrap gap-2">{["InPerson", "Phone", "Video"].map((md) => (
                <Pressable key={md} onPress={() => setMode(md)} accessibilityRole="radio" accessibilityState={{ selected: mode === md }}
                  className={`rounded-full border px-3.5 py-1.5 ${mode === md ? "border-primary-600 bg-primary-50 dark:bg-primary-700/30" : "border-slate-300 dark:border-slate-700"}`}>
                  <Text className={`text-sm ${mode === md ? "text-primary-700 dark:text-primary-100" : "text-slate-600 dark:text-slate-300"}`}>{t(`mode_${md}` as TKey)}</Text></Pressable>))}</View></View>
            <View className="gap-1.5"><Text className="text-sm font-medium text-slate-700 dark:text-slate-300">{t("length")}</Text>
              <View className="flex-row gap-2">{[10, 15, 30].map((n) => (
                <Pressable key={n} onPress={() => setMinutes(n)} accessibilityRole="radio" accessibilityState={{ selected: minutes === n }}
                  className={`rounded-full border px-3.5 py-1.5 ${minutes === n ? "border-primary-600 bg-primary-50 dark:bg-primary-700/30" : "border-slate-300 dark:border-slate-700"}`}>
                  <Text className={`text-sm ${minutes === n ? "text-primary-700 dark:text-primary-100" : "text-slate-600 dark:text-slate-300"}`}>{n} {t("minutes")}</Text></Pressable>))}</View></View>
            <Input label={t("agenda")} value={agenda} onChangeText={setAgenda} multiline maxLength={500} className="h-24 py-3" textAlignVertical="top" />
            <Button title={t("send")} loading={busy} onPress={async () => {
              const iso = parseLocal(time);
              if (!iso) { notify(t("invalidDate")); return; }
              setBusy(true);
              try {
                await api.post("/meetings", { studentId: who.studentId, teacherId: asParent ? who.teacherId : null, parentId: asParent ? null : who.parentId, scheduledAt: iso, durationMinutes: minutes, mode, agenda: agenda || null });
                void qc.invalidateQueries({ queryKey: ["meetings"] }); router.back();
              } catch (e) { notify(errText(e)); } finally { setBusy(false); }
            }} />
          </View>
        </Card>
      )}
    </Screen>
  );
}
