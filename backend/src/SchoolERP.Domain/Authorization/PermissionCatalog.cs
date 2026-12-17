using SchoolERP.Domain.Enums;

namespace SchoolERP.Domain.Authorization;

/// <summary>
/// The global list of permission codes. Seeded into the Permissions table at startup.
/// Roles are configurable per school; DefaultGrants only gives each school a sensible start.
/// </summary>
public static class PermissionCatalog
{
    public sealed record Entry(string Code, string Module, string Description);

    public static class Codes
    {
        public const string SchoolRead = "school.read";
        public const string SchoolManage = "school.manage";
        public const string UsersRead = "users.read";
        public const string UsersManage = "users.manage";
        public const string RolesRead = "roles.read";
        public const string RolesManage = "roles.manage";
        public const string AuditRead = "audit.read";

        public const string AcademicsRead = "academics.read";
        public const string AcademicsManage = "academics.manage";
        public const string StudentsRead = "students.read";
        public const string StudentsManage = "students.manage";
        public const string ParentsRead = "parents.read";
        public const string ParentsManage = "parents.manage";
        public const string EmployeesRead = "employees.read";
        public const string EmployeesManage = "employees.manage";
        public const string SalaryManage = "salary.manage";

        public const string AttendanceRead = "attendance.read";
        public const string AttendanceMark = "attendance.mark";
        public const string AttendanceEdit = "attendance.edit";
        public const string HomeworkRead = "homework.read";
        public const string HomeworkManage = "homework.manage";
        public const string HomeworkSubmit = "homework.submit";
        public const string ExamsRead = "exams.read";
        public const string ExamsManage = "exams.manage";
        public const string MarksEnter = "marks.enter";
        public const string ResultsApprove = "results.approve";
        public const string TimetableRead = "timetable.read";
        public const string TimetableManage = "timetable.manage";

        public const string FeesRead = "fees.read";
        public const string FeesConfigure = "fees.configure";
        public const string FeesCollect = "fees.collect";
        public const string FeesPayOnline = "fees.pay_online";
        public const string FeesConcession = "fees.concession";
        public const string FeesRefundRequest = "fees.refund.request";
        public const string FeesRefundApprove = "fees.refund.approve";
        public const string ReceiptsCancel = "receipts.cancel";
        public const string GatewayManage = "payments.gateway.manage";
        public const string FinanceReports = "finance.reports";

        public const string CommunicationRead = "communication.read";
        public const string CommunicationSend = "communication.send";
        public const string AnnouncementsManage = "announcements.manage";
        public const string LeaveApply = "leave.apply";
        public const string LeaveApprove = "leave.approve";

        public const string LibraryRead = "library.read";
        public const string LibraryManage = "library.manage";
        public const string TransportRead = "transport.read";
        public const string TransportManage = "transport.manage";
        public const string AdmissionsManage = "admissions.manage";
        public const string ReportsRead = "reports.read";
    }

    public static readonly IReadOnlyList<Entry> All =
    [
        new(Codes.SchoolRead, "School", "View school profile and configuration"),
        new(Codes.SchoolManage, "School", "Edit school profile, branches, sessions, settings"),
        new(Codes.UsersRead, "Identity", "View users"),
        new(Codes.UsersManage, "Identity", "Create, edit, activate, deactivate users and assign roles"),
        new(Codes.RolesRead, "Identity", "View roles and permissions"),
        new(Codes.RolesManage, "Identity", "Create roles and change role permissions"),
        new(Codes.AuditRead, "Identity", "View audit and login history"),
        new(Codes.AcademicsRead, "Academics", "View classes, sections, subjects"),
        new(Codes.AcademicsManage, "Academics", "Manage classes, sections, subjects, assignments"),
        new(Codes.StudentsRead, "Students", "View student records"),
        new(Codes.StudentsManage, "Students", "Admit, edit, promote, transfer, withdraw students"),
        new(Codes.ParentsRead, "Parents", "View parent records"),
        new(Codes.ParentsManage, "Parents", "Manage parents and child mapping"),
        new(Codes.EmployeesRead, "Employees", "View teacher and staff records"),
        new(Codes.EmployeesManage, "Employees", "Manage teachers and staff"),
        new(Codes.SalaryManage, "Employees", "Manage salaries"),
        new(Codes.AttendanceRead, "Attendance", "View attendance"),
        new(Codes.AttendanceMark, "Attendance", "Mark attendance"),
        new(Codes.AttendanceEdit, "Attendance", "Correct attendance after marking"),
        new(Codes.HomeworkRead, "Homework", "View homework"),
        new(Codes.HomeworkManage, "Homework", "Create and evaluate homework"),
        new(Codes.HomeworkSubmit, "Homework", "Submit homework"),
        new(Codes.ExamsRead, "Examinations", "View examinations and results"),
        new(Codes.ExamsManage, "Examinations", "Create examinations and schedules"),
        new(Codes.MarksEnter, "Examinations", "Enter marks and remarks"),
        new(Codes.ResultsApprove, "Examinations", "Approve and publish results"),
        new(Codes.TimetableRead, "Timetable", "View timetables"),
        new(Codes.TimetableManage, "Timetable", "Manage timetables and substitutes"),
        new(Codes.FeesRead, "Fees", "View fee structures, demands and payments"),
        new(Codes.FeesConfigure, "Fees", "Configure fee heads, structures, installments, late-fee rules"),
        new(Codes.FeesCollect, "Fees", "Collect fees at the counter and print receipts"),
        new(Codes.FeesPayOnline, "Fees", "Pay fees online for linked students"),
        new(Codes.FeesConcession, "Fees", "Grant discounts and concessions"),
        new(Codes.FeesRefundRequest, "Fees", "Request refunds"),
        new(Codes.FeesRefundApprove, "Fees", "Approve refunds"),
        new(Codes.ReceiptsCancel, "Fees", "Cancel receipts (with reversal)"),
        new(Codes.GatewayManage, "Fees", "Configure payment gateways"),
        new(Codes.FinanceReports, "Fees", "View financial reports and reconciliation"),
        new(Codes.CommunicationRead, "Communication", "Read messages and circulars"),
        new(Codes.CommunicationSend, "Communication", "Send messages"),
        new(Codes.AnnouncementsManage, "Communication", "Publish announcements and circulars"),
        new(Codes.LeaveApply, "Leave", "Apply for leave"),
        new(Codes.LeaveApprove, "Leave", "Approve leave"),
        new(Codes.LibraryRead, "Library", "View library catalog"),
        new(Codes.LibraryManage, "Library", "Manage books, issues and returns"),
        new(Codes.TransportRead, "Transport", "View transport details"),
        new(Codes.TransportManage, "Transport", "Manage vehicles, drivers, routes"),
        new(Codes.AdmissionsManage, "Admissions", "Process admission enquiries and applications"),
        new(Codes.ReportsRead, "Reports", "View reports and analytics"),
    ];

    /// <summary>Starting permissions for the system roles created for every new school.</summary>
    public static IReadOnlyList<string> DefaultGrants(SystemRole role)
    {
        static string[] Except(params string[] excluded) => All.Select(e => e.Code).Except(excluded).ToArray();
        return role switch
        {
            SystemRole.SchoolAdmin => All.Select(e => e.Code).ToArray(),
            SystemRole.Principal => Except(Codes.GatewayManage, Codes.SalaryManage, Codes.FeesCollect, Codes.RolesManage),
            SystemRole.Accountant =>
            [
                Codes.SchoolRead, Codes.StudentsRead, Codes.ParentsRead, Codes.AcademicsRead, Codes.FeesRead,
                Codes.FeesConfigure, Codes.FeesCollect, Codes.FeesConcession, Codes.FeesRefundRequest,
                Codes.FeesRefundApprove, Codes.ReceiptsCancel, Codes.FinanceReports, Codes.ReportsRead, Codes.SalaryManage
            ],
            SystemRole.Cashier =>
            [
                Codes.StudentsRead, Codes.AcademicsRead, Codes.FeesRead, Codes.FeesCollect, Codes.FeesRefundRequest
            ],
            SystemRole.Teacher =>
            [
                Codes.AcademicsRead, Codes.StudentsRead, Codes.AttendanceRead, Codes.AttendanceMark, Codes.HomeworkRead,
                Codes.HomeworkManage, Codes.ExamsRead, Codes.MarksEnter, Codes.TimetableRead, Codes.CommunicationRead,
                Codes.CommunicationSend, Codes.LeaveApply, Codes.LibraryRead
            ],
            SystemRole.Parent =>
            [
                Codes.AttendanceRead, Codes.HomeworkRead, Codes.ExamsRead, Codes.TimetableRead, Codes.FeesRead,
                Codes.FeesPayOnline, Codes.CommunicationRead, Codes.CommunicationSend, Codes.LeaveApply, Codes.TransportRead,
                Codes.LibraryRead
            ],
            SystemRole.Student =>
            [
                Codes.AttendanceRead, Codes.HomeworkRead, Codes.HomeworkSubmit, Codes.ExamsRead, Codes.TimetableRead,
                Codes.CommunicationRead, Codes.LibraryRead, Codes.AcademicsRead, Codes.FeesRead
            ],
            SystemRole.Librarian => [Codes.LibraryRead, Codes.LibraryManage, Codes.StudentsRead, Codes.ReportsRead],
            SystemRole.TransportManager => [Codes.TransportRead, Codes.TransportManage, Codes.StudentsRead, Codes.ReportsRead],
            _ => []
        };
    }

    public static string RoleName(SystemRole role) => role switch
    {
        SystemRole.SchoolAdmin => "School Admin",
        SystemRole.Accountant => "Accountant",
        SystemRole.TransportManager => "Transport Manager",
        _ => role.ToString()
    };
}
