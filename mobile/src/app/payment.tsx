import * as WebBrowser from "expo-web-browser";
import { router } from "expo-router";
import { useEffect } from "react";
import { ActivityIndicator, Text, View } from "react-native";
import { useI18n } from "@/lib/i18n";

// The hosted checkout page sends the parent back to schoolerp://payment (or /payment on the web build). On the web this
// closes the checkout window and hands control back to the fee screen; on a phone the auth session has already done that.
WebBrowser.maybeCompleteAuthSession();

export default function PaymentReturn() {
  const { t } = useI18n();
  useEffect(() => { const id = setTimeout(() => { if (router.canGoBack()) router.back(); else router.replace("/"); }, 800); return () => clearTimeout(id); }, []);
  return (
    <View className="flex-1 items-center justify-center gap-3 bg-canvas dark:bg-slate-950">
      <ActivityIndicator />
      <Text className="text-base text-slate-600 dark:text-slate-300">{t("payReturning")}</Text>
    </View>
  );
}
