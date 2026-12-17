import { router } from "expo-router";
import { View } from "react-native";
import { Avatar, Card, Divider, Row } from "@/components/ui";
import { useChild } from "@/lib/child";
import { useI18n } from "@/lib/i18n";
import { ProfileScreen } from "@/screens/common";

export default function ParentProfile() {
  const { t } = useI18n();
  const { children } = useChild();
  return (
    <ProfileScreen extra={children.length > 0 && (
      <Card title={t("children")}>
        {children.map((c, i) => (
          <View key={c.studentId}>
            {i > 0 && <Divider />}
            <Row left={<Avatar fileId={c.photoFileId} name={c.fullName} size={40} />} title={c.fullName}
              subtitle={`${c.className ?? ""} ${c.sectionName ?? ""} · ${c.relationship}`}
              onPress={() => router.push({ pathname: "/id-card", params: { studentId: c.studentId } })} />
          </View>
        ))}
      </Card>
    )} />
  );
}
