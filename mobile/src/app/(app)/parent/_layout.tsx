import { BookOpen, CalendarCheck, Home, NotebookPen, UserRound } from "lucide-react-native";
import { RoleTabs } from "@/components/role-tabs";
import { ChildProvider } from "@/lib/child";

export default function ParentTabs() {
  return (
    <ChildProvider>
      <RoleTabs tabs={[
        { name: "index", label: "home", icon: Home }, { name: "attendance", label: "attendance", icon: CalendarCheck },
        { name: "homework", label: "homework", icon: NotebookPen }, { name: "academics", label: "academics", icon: BookOpen },
        { name: "profile", label: "profile", icon: UserRound },
      ]} />
    </ChildProvider>
  );
}
