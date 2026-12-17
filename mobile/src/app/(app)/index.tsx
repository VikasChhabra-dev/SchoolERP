import { Redirect } from "expo-router";
import { Text, View } from "react-native";
import { Button } from "@/components/ui";
import { useAuth } from "@/lib/auth";
import { useI18n } from "@/lib/i18n";

/** Sends the user to their role's tabs. Staff/admin accounts are pointed to the admin website. */
export default function Entry() {
  const { activeRole, signOut, user } = useAuth();
  const { t } = useI18n();
  // The API answers only account endpoints until required two-step setup is done; that happens on the website.
  if (user?.twoFactorSetupRequired) return (
    <View className="flex-1 items-center justify-center gap-4 bg-canvas p-8 dark:bg-slate-950">
      <Text className="text-center text-lg font-semibold text-ink dark:text-white">{t("twoFactorTitle")}</Text>
      <Text className="text-center text-base text-ink dark:text-slate-100">{t("twoFactorSetupWeb")}</Text>
      <Button title={t("signOut")} variant="secondary" onPress={signOut} />
    </View>
  );
  if (activeRole === "Student") return <Redirect href="/student" />;
  if (activeRole === "Parent") return <Redirect href="/parent" />;
  if (activeRole === "Teacher") return <Redirect href="/teacher" />;
  return (
    <View className="flex-1 items-center justify-center gap-4 bg-canvas p-8 dark:bg-slate-950">
      <Text className="text-center text-base text-ink dark:text-slate-100">{t("noAccess")}</Text>
      <Button title={t("signOut")} variant="secondary" onPress={signOut} />
    </View>
  );
}
