import { zodResolver } from "@hookform/resolvers/zod";
import { Link } from "expo-router";
import { GraduationCap, ShieldCheck } from "lucide-react-native";
import { useEffect, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { KeyboardAvoidingView, Platform, Pressable, ScrollView, Text, View } from "react-native";
import { z } from "zod";
import { Button, Input, Page } from "@/components/ui";
import { publicPost } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useI18n } from "@/lib/i18n";
import { KEYS, storage } from "@/lib/storage";

/** Sign in with password, or with a one-time code sent to the mobile/email on file. */
export default function SignIn() {
  const { t, lang, setLang } = useI18n();
  const { signIn, signInWithOtp, verifyTwoFactor } = useAuth();
  const [mode, setMode] = useState<"password" | "otp">("password");
  const [twoFactor, setTwoFactor] = useState(false);
  const [codeSent, setCodeSent] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const schema = z.object({
    schoolCode: z.string().trim().min(1, t("required")).max(20),
    identifier: z.string().trim().min(1, t("required")),
    secret: z.string().min(1, t("required")),
  });
  type V = z.infer<typeof schema>;
  const { control, handleSubmit, setValue, getValues, trigger, formState: { errors } } = useForm<V>({
    resolver: zodResolver(schema), defaultValues: { schoolCode: "", identifier: "", secret: "" },
  });
  useEffect(() => { storage.get(KEYS.schoolCode).then((c) => c && setValue("schoolCode", c)); }, [setValue]);

  const run = async (fn: () => Promise<void>) => {
    setError(null); setBusy(true);
    try { await fn(); } catch (e) { setError(e instanceof Error ? e.message : t("error")); } finally { setBusy(false); }
  };

  const sendCode = async () => {
    if (!(await trigger(["schoolCode", "identifier"]))) return;
    const v = getValues();
    await run(async () => {
      await publicPost("/auth/otp/request", { schoolCode: v.schoolCode, identifier: v.identifier, purpose: "login" });
      setCodeSent(true);
    });
  };

  const submit = handleSubmit((v) => run(async () => {
    const step = mode === "password" ? await signIn(v.schoolCode, v.identifier, v.secret) : await signInWithOtp(v.schoolCode, v.identifier, v.secret);
    if (step === "twoFactor") { setTwoFactor(true); setValue("secret", ""); }
  }));

  if (twoFactor) return <TwoFactorStep onBack={() => { setTwoFactor(false); setCodeSent(false); setError(null); }} verify={verifyTwoFactor} />;

  return (
    <Page>
      <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : undefined} className="flex-1">
        <ScrollView contentContainerClassName="flex-grow justify-center gap-5 p-6" keyboardShouldPersistTaps="handled">
          <View className="items-end">
            <Pressable onPress={() => setLang(lang === "en" ? "hi" : "en")} accessibilityRole="button" className="rounded-full border border-slate-300 px-3 py-1 dark:border-slate-700">
              <Text className="text-sm text-slate-700 dark:text-slate-300">{lang === "en" ? "हिन्दी" : "English"}</Text>
            </Pressable>
          </View>
          <View className="items-center gap-3">
            <View className="h-16 w-16 items-center justify-center rounded-2xl bg-primary-600"><GraduationCap size={34} color="#fff" /></View>
            <Text className="text-2xl font-bold text-ink dark:text-white">{t("signIn")}</Text>
            <Text className="text-center text-sm text-slate-500">{t("signInSubtitle")}</Text>
          </View>
          {error && <View className="rounded-xl bg-red-50 p-3 dark:bg-red-950/50"><Text className="text-sm text-red-800 dark:text-red-200">{error}</Text></View>}
          <Controller control={control} name="schoolCode" render={({ field }) => (
            <Input label={t("schoolCode")} autoCapitalize="characters" autoCorrect={false} value={field.value} onChangeText={field.onChange} error={errors.schoolCode?.message} />
          )} />
          <Controller control={control} name="identifier" render={({ field }) => (
            <Input label={t("identifier")} autoCapitalize="none" autoCorrect={false} autoComplete="username" value={field.value} onChangeText={field.onChange} error={errors.identifier?.message} />
          )} />
          {mode === "otp" && !codeSent ? (
            <Button title={t("sendCode")} loading={busy} onPress={sendCode} />
          ) : (
            <>
              {mode === "otp" && <Text className="text-sm text-secondary-700 dark:text-teal-200">{t("codeSent")}</Text>}
              <Controller control={control} name="secret" render={({ field }) => mode === "password" ? (
                <Input label={t("password")} secureTextEntry autoComplete="password" value={field.value} onChangeText={field.onChange} error={errors.secret?.message} onSubmitEditing={() => void submit()} />
              ) : (
                <Input label={t("code")} keyboardType="number-pad" maxLength={6} autoComplete="one-time-code" value={field.value} onChangeText={field.onChange} error={errors.secret?.message} onSubmitEditing={() => void submit()} />
              )} />
              <Button title={mode === "password" ? t("signIn") : t("verify")} loading={busy} onPress={() => void submit()} />
            </>
          )}
          <Button variant="ghost" title={mode === "password" ? t("useOtp") : t("usePassword")}
            onPress={() => { setMode(mode === "password" ? "otp" : "password"); setCodeSent(false); setValue("secret", ""); setError(null); }} />
          <Link href="/forgot" asChild>
            <Pressable accessibilityRole="link"><Text className="text-center text-sm text-primary-700 dark:text-primary-100">{t("forgotPassword")}</Text></Pressable>
          </Link>
        </ScrollView>
      </KeyboardAvoidingView>
    </Page>
  );
}

function TwoFactorStep({ onBack, verify }: { onBack: () => void; verify: (code: string) => Promise<void> }) {
  const { t } = useI18n();
  const [recovery, setRecovery] = useState(false);
  const [code, setCode] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    const ok = recovery ? code.replace(/[^a-z0-9]/gi, "").length === 10 : /^\d{6}$/.test(code.trim());
    if (!ok) { setError(t("required")); return; }
    setError(null); setBusy(true);
    try { await verify(code.trim()); }
    catch (e) {
      const msg = e instanceof Error ? e.message : t("error");
      if (/expired|Too many/.test(msg)) { onBack(); return; }
      setError(msg); setCode("");
    } finally { setBusy(false); }
  };
  return (
    <Page>
      <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : undefined} className="flex-1">
        <ScrollView contentContainerClassName="flex-grow justify-center gap-5 p-6" keyboardShouldPersistTaps="handled">
          <View className="items-center gap-3">
            <View className="h-16 w-16 items-center justify-center rounded-2xl bg-primary-600"><ShieldCheck size={32} color="#fff" /></View>
            <Text className="text-2xl font-bold text-ink dark:text-white">{t("twoFactorTitle")}</Text>
            <Text className="text-center text-sm text-slate-500">{recovery ? t("recoveryHint") : t("twoFactorHint")}</Text>
          </View>
          {error && <View className="rounded-xl bg-red-50 p-3 dark:bg-red-950/50"><Text className="text-sm text-red-800 dark:text-red-200">{error}</Text></View>}
          <Input label={recovery ? t("recoveryCode") : t("code")} value={code} onChangeText={setCode} autoFocus
            keyboardType={recovery ? "default" : "number-pad"} autoCapitalize="none" autoCorrect={false} maxLength={recovery ? 11 : 6}
            autoComplete="one-time-code" onSubmitEditing={() => void submit()} />
          <Button title={t("verify")} loading={busy} onPress={() => void submit()} />
          <Button variant="ghost" title={recovery ? t("useAuthenticator") : t("useRecovery")} onPress={() => { setRecovery(!recovery); setCode(""); setError(null); }} />
          <Button variant="ghost" title={t("backToSignIn")} onPress={onBack} />
          <Text className="text-center text-xs text-slate-500">{t("lostPhone")}</Text>
        </ScrollView>
      </KeyboardAvoidingView>
    </Page>
  );
}
