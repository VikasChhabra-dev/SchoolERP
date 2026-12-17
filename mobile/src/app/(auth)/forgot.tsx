import { router } from "expo-router";
import { useEffect, useState } from "react";
import { ScrollView, Text, View } from "react-native";
import { Button, Input, Page } from "@/components/ui";
import { publicPost } from "@/lib/api";
import { useI18n } from "@/lib/i18n";
import { KEYS, storage } from "@/lib/storage";

/** Forgot password and first-time activation: request a code, then set a password. */
export default function Forgot() {
  const { t } = useI18n();
  const [schoolCode, setSchoolCode] = useState("");
  const [identifier, setIdentifier] = useState("");
  const [code, setCode] = useState("");
  const [password, setPassword] = useState("");
  const [step, setStep] = useState<"request" | "reset" | "done">("request");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => { storage.get(KEYS.schoolCode).then((c) => c && setSchoolCode(c)); }, []);

  const strong = password.length >= 8 && /[A-Za-z]/.test(password) && /\d/.test(password);
  const run = async (fn: () => Promise<void>) => {
    setError(null); setBusy(true);
    try { await fn(); } catch (e) { setError(e instanceof Error ? e.message : t("error")); } finally { setBusy(false); }
  };

  return (
    <Page>
      <ScrollView contentContainerClassName="flex-grow justify-center gap-4 p-6" keyboardShouldPersistTaps="handled">
        <Text className="text-2xl font-bold text-ink dark:text-white">{t("forgotPassword")}</Text>
        {error && <View className="rounded-xl bg-red-50 p-3"><Text className="text-sm text-red-800">{error}</Text></View>}
        {step === "done" ? (
          <>
            <Text className="text-base text-secondary-700 dark:text-teal-200">{t("passwordSet")}</Text>
            <Button title={t("backToSignIn")} onPress={() => router.replace("/sign-in")} />
          </>
        ) : (
          <>
            <Input label={t("schoolCode")} autoCapitalize="characters" value={schoolCode} onChangeText={setSchoolCode} editable={step === "request"} />
            <Input label={t("identifier")} autoCapitalize="none" value={identifier} onChangeText={setIdentifier} editable={step === "request"} />
            {step === "request" ? (
              <Button title={t("sendCode")} loading={busy} disabled={!schoolCode.trim() || !identifier.trim()}
                onPress={() => run(async () => { await publicPost("/auth/otp/request", { schoolCode, identifier, purpose: "reset" }); setStep("reset"); })} />
            ) : (
              <>
                <Text className="text-sm text-secondary-700 dark:text-teal-200">{t("codeSent")}</Text>
                <Input label={t("code")} keyboardType="number-pad" maxLength={6} value={code} onChangeText={setCode} />
                <Input label={t("newPassword")} secureTextEntry value={password} onChangeText={setPassword} hint={t("passwordRules")} />
                <Button title={t("setPassword")} loading={busy} disabled={code.length !== 6 || !strong}
                  onPress={() => run(async () => { await publicPost("/auth/password/reset", { schoolCode, identifier, code, newPassword: password }); setStep("done"); })} />
              </>
            )}
            <Button variant="ghost" title={t("backToSignIn")} onPress={() => router.back()} />
          </>
        )}
      </ScrollView>
    </Page>
  );
}
