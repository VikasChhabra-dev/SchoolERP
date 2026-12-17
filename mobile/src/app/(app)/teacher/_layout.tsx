import { CalendarCheck, Home, NotebookPen, UserRound, Users } from "lucide-react-native";
import { RoleTabs } from "@/components/role-tabs";

export default function TeacherTabs() {
  return <RoleTabs tabs={[
    { name: "index", label: "home", icon: Home }, { name: "attendance", label: "attendance", icon: CalendarCheck },
    { name: "homework", label: "homework", icon: NotebookPen }, { name: "classes", label: "classes", icon: Users },
    { name: "profile", label: "profile", icon: UserRound },
  ]} />;
}
