import { Tabs } from "expo-router/js-tabs";
import type { LucideIcon } from "lucide-react-native";
import { useI18n, type TKey } from "@/lib/i18n";
import { useTheme } from "@/lib/theme";
import { BellButton } from "@/screens/communication";

export type TabDef = { name: string; label: TKey; icon: LucideIcon };

/** Bottom tabs for a role (spec §24). Each role passes its own five tabs. */
export function RoleTabs({ tabs }: { tabs: TabDef[] }) {
  const { t } = useI18n();
  const { colors } = useTheme();
  return (
    <Tabs screenOptions={{
      tabBarActiveTintColor: colors.primary, tabBarInactiveTintColor: colors.muted,
      tabBarStyle: { backgroundColor: colors.card, borderTopColor: colors.border },
      headerStyle: { backgroundColor: colors.card }, headerTintColor: colors.text, headerShadowVisible: false,
      headerRight: () => <BellButton />,
    }}>
      {tabs.map((tab) => (
        <Tabs.Screen key={tab.name} name={tab.name}
          options={{ title: t(tab.label), tabBarIcon: ({ color, size }) => <tab.icon color={color} size={size - 2} /> }} />
      ))}
    </Tabs>
  );
}
