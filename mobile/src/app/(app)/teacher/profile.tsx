import { router } from "expo-router";
import { ReceiptText } from "lucide-react-native";
import { Card, Row } from "@/components/ui";
import { useI18n } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import { ProfileScreen } from "@/screens/common";

export default function TeacherProfile() {
  const { t } = useI18n();
  const { colors } = useTheme();
  return <ProfileScreen extra={<Card><Row left={<ReceiptText size={20} color={colors.primary} />} title={t("myPayslips")} onPress={() => router.push("/payslips")} /></Card>} />;
}
