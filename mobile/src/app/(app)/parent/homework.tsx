import { ChildSwitcher } from "@/components/child-switcher";
import { useChild } from "@/lib/child";
import { StudentHomeworkScreen } from "@/screens/homework";

export default function ParentHomework() {
  const { child } = useChild();
  return <StudentHomeworkScreen key={child?.studentId} studentId={child?.studentId} header={<ChildSwitcher />} />;
}
