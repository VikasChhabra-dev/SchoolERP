import { Pressable, ScrollView, Text, View } from "react-native";
import { useChild } from "@/lib/child";
import { useI18n } from "@/lib/i18n";
import { Avatar, Empty, ErrorView } from "./ui";

/** Chips to switch between a parent's children (spec §5: "manage multiple children using a single login"). */
export function ChildSwitcher() {
  const { t } = useI18n();
  const { children, child, select, error, refetch, loading } = useChild();
  if (error) return <ErrorView error={error} onRetry={refetch} />;
  if (!loading && children.length === 0) return <Empty title={t("noChildren")} />;
  if (children.length <= 1) return null;
  return (
    <View className="gap-2">
      <Text className="text-xs font-semibold uppercase tracking-wide text-slate-500">{t("switchChild")}</Text>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerClassName="gap-2">
        {children.map((c) => {
          const on = c.studentId === child?.studentId;
          return (
            <Pressable key={c.studentId} onPress={() => select(c.studentId)} accessibilityRole="button" accessibilityState={{ selected: on }}
              className={`flex-row items-center gap-2 rounded-full border py-1.5 pl-1.5 pr-3 ${on ? "border-primary-600 bg-primary-50 dark:bg-primary-700/30" : "border-slate-300 bg-white dark:border-slate-700 dark:bg-slate-900"}`}>
              <Avatar fileId={c.photoFileId} name={c.fullName} size={28} />
              <View>
                <Text className={`text-sm font-medium ${on ? "text-primary-700 dark:text-primary-100" : "text-ink dark:text-slate-100"}`}>{c.fullName.split(" ")[0]}</Text>
                <Text className="text-[10px] text-slate-500">{c.className} {c.sectionName}</Text>
              </View>
            </Pressable>
          );
        })}
      </ScrollView>
    </View>
  );
}
