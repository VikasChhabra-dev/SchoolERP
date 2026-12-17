import { ChildSwitcher } from "@/components/child-switcher";
import { useChild } from "@/lib/child";
import { StudentAttendanceScreen } from "@/screens/attendance";

export default function ParentAttendance() {
  const { child } = useChild();
  return <StudentAttendanceScreen key={child?.studentId} studentId={child?.studentId} header={<ChildSwitcher />} canApply />;
}
