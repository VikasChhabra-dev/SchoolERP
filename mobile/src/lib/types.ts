// Mirrors the API contracts. Enums are strings.

export type Role = "Student" | "Parent" | "Teacher";

export type UserProfile = {
  id: string; fullName: string; email?: string; mobile?: string; schoolId?: string; schoolCode?: string; schoolName?: string;
  roles: string[]; permissions: string[]; isSuperAdmin: boolean; mustSetPassword: boolean; preferredLanguage: string;
  twoFactorEnabled?: boolean; twoFactorSetupRequired?: boolean;
};

/** Sign-in answer when the account uses two-step verification. */
export type TwoFactorChallenge = { requiresTwoFactor: true; challengeToken: string; expiresAt: string };

export type AuthResponse = {
  accessToken: string; accessTokenExpiresAt: string; refreshToken: string; refreshTokenExpiresAt: string; user: UserProfile;
};

export type CalendarEntry = { kind: "holiday" | "event" | "exam" | "paper" | "fee"; id: string; title: string; from: string; to: string; detail?: string };
export type CalendarView = { from: string; to: string; entries: CalendarEntry[]; workingDays: number };
export type UpcomingModule = { key: "attendance" | "homework" | "exams" | "fees" | "payments" | "timetable" | "announcements"; phase: number };

export type ChildSummary = {
  studentId: string; fullName: string; admissionNumber: string; photoFileId?: string; className?: string; sectionName?: string;
  rollNumber?: number; relationship: string; canPayFees: boolean; status: string;
};

export type SubjectTeacher = { subjectId: string; subjectCode: string; subjectName: string; teacherName?: string; periodsPerWeek: number };
export type SessionProgress = { sessionName: string; startDate: string; endDate: string; workingDaysSoFar: number; workingDaysTotal: number };

export type StudentDashboard = {
  studentId: string; fullName: string; admissionNumber: string; photoFileId?: string; className?: string; sectionName?: string;
  rollNumber?: number; sectionId?: string; classTeacherName?: string; session?: SessionProgress; todayIsHoliday: boolean;
  todayHolidayName?: string; subjects: SubjectTeacher[]; upcoming: CalendarEntry[]; comingSoon: UpcomingModule[];
  attendance?: AttendanceSnapshot; homework?: HomeworkSnapshot; exams?: ExamSnapshot; fees?: FeeSnapshot;
};

export type TeachingSection = {
  sectionId: string; className: string; sectionName: string; studentCount: number; isClassTeacher: boolean; subjects: string[]; periodsPerWeek: number;
};

export type TeacherDashboard = {
  teacherId: string; fullName: string; employeeCode: string; photoFileId?: string; sessionName?: string; sections: TeachingSection[];
  totalStudents: number; periodsPerWeek: number; classTeacherOf?: string; todayIsHoliday: boolean; todayHolidayName?: string;
  upcoming: CalendarEntry[]; comingSoon: UpcomingModule[]; attendanceToday: SectionToMark[]; leaveRequestsToReview: number; submissionsToEvaluate: number; homeworkDueThisWeek: number; marksSheetsToComplete: number;
};

export type StudentListItem = {
  id: string; admissionNumber: string; fullName: string; gender: string; dateOfBirth: string; sectionId?: string; className?: string;
  sectionName?: string; rollNumber?: number; status: string; primaryParentName?: string; primaryParentMobile?: string; photoFileId?: string;
};
export type Paged<T> = { items: T[]; page: number; pageSize: number; totalCount: number; totalPages: number };

export type ParentLink = { parentId: string; fullName: string; mobile: string; email?: string; relationship: string; isPrimaryContact: boolean };
export type StudentDetail = {
  id: string; admissionNumber: string; fullName: string; dateOfBirth: string; gender: string; bloodGroup?: string; address?: string;
  status: string; photoFileId?: string; current?: { className: string; sectionName: string; rollNumber?: number; sessionName: string };
  parents: ParentLink[];
};

export type IdCard = {
  schoolName: string; schoolLogoFileId?: string; schoolAddress: string; schoolPhone: string; studentId: string; studentName: string;
  admissionNumber: string; className?: string; sectionName?: string; rollNumber?: number; dateOfBirth: string; bloodGroup?: string;
  photoFileId?: string; parentName?: string; parentMobile?: string; sessionName?: string; validTill?: string; qrPayload: string;
};

// ---------------- Attendance & leave (Phase 6) ----------------

export type AttendanceStatus = "Present" | "Absent" | "Late" | "Leave" | "HalfDay" | "Holiday";
export type LeaveStatus = "Pending" | "Approved" | "Rejected" | "Cancelled";
export type AttendanceCounts = { marked: number; present: number; absent: number; late: number; leave: number; halfDay: number; percentage?: number };
export type DayMark = { date: string; kind: "working" | "holiday" | "weekend" | "future" | "before-session"; status?: AttendanceStatus; arrivalTime?: string; remarks?: string; holidayName?: string };
export type AttendanceSnapshot = { today?: AttendanceStatus; month: AttendanceCounts; session: AttendanceCounts; threshold: number; pendingLeaveRequests: number };
export type StudentAttendanceSummary = { studentId: string; fullName: string; from: string; to: string; workingDays: number; range: AttendanceCounts; session: AttendanceCounts; threshold: number; days: DayMark[] };
export type SectionToMark = { sectionId: string; className: string; sectionName: string; strength: number; marked: boolean; present: number; absent: number; onLeave: number };
export type StudentLeaveItem = {
  id: string; studentId: string; studentName: string; className?: string; sectionName?: string; rollNumber?: number; fromDate: string; toDate: string; days: number;
  reason: string; status: LeaveStatus; appliedByName: string; appliedAt: string; reviewedByName?: string; reviewedAt?: string; reviewComment?: string; canReview: boolean; canCancel: boolean;
};
export type SectionAttendanceStatus = { sectionId: string; className: string; sectionName: string; strength: number; isClassTeacher: boolean; canMark: boolean; marked: boolean; periodsMarked: number; present: number; absent: number; late: number; onLeave: number; halfDay: number };
export type SectionsForDate = { date: string; isWorkingDay: boolean; holidayName?: string; mode: "Daily" | "PeriodWise"; periodsPerDay: number; sections: SectionAttendanceStatus[] };
export type SheetRow = { studentId: string; rollNumber?: number; fullName: string; admissionNumber: string; photoFileId?: string; status?: AttendanceStatus; arrivalTime?: string; onApprovedLeave: boolean; suggested: AttendanceStatus };
export type AttendanceSheet = {
  sectionId: string; className: string; sectionName: string; date: string; periodNumber: number; subjectId?: string; mode: "Daily" | "PeriodWise"; periodsPerDay: number;
  isWorkingDay: boolean; holidayName?: string; isMarked: boolean; markedAt?: string; markedByName?: string; canEdit: boolean; needsReason: boolean; lockedReason?: string;
  students: SheetRow[]; subjects: { subjectId: string; code: string; name: string }[];
};
export type LeaveBalance = { leaveTypeId: string; code: string; name: string; quota?: number | null; adjusted: number; used: number; pending: number; available?: number | null };
export type LeaveTypeItem = { id: string; code: string; name: string; annualQuota?: number | null; isPaid: boolean; allowHalfDay: boolean };
export type StaffLeaveItem = { id: string; leaveCode: string; leaveName: string; fromDate: string; toDate: string; isHalfDay: boolean; days: number; reason: string; status: LeaveStatus; reviewComment?: string; canCancel: boolean };
export type MyLeave = { sessionName: string; leaveTypes: LeaveTypeItem[]; balances: LeaveBalance[]; applications: StaffLeaveItem[] };
export type MyStaffDay = {
  employeeId: string; fullName: string; today: string; isWorkingDay: boolean; holidayName?: string; status?: AttendanceStatus; checkIn?: string; checkOut?: string;
  selfCheckInEnabled: boolean; needsLocation: boolean; leaveToday?: string; month: DayMark[]; balances: LeaveBalance[];
};

// ---------------- Homework & study material (Phase 7) ----------------

export type SubmissionStatus = "Pending" | "Submitted" | "Late" | "Evaluated" | "Returned";
export type FileRef = { id: string; fileName: string; contentType: string; sizeBytes: number };
export type HomeworkStats = { students: number; submitted: number; late: number; evaluated: number; returned: number; pending: number };
export type MyHomeworkState = { studentId: string; status: SubmissionStatus; isLate: boolean; submittedAt?: string; score?: number; feedback?: string };
export type HomeworkListItem = {
  id: string; title: string; subjectName: string; teacherName: string; assignedAt: string; dueAt: string; requiresSubmission: boolean; maxScore?: number;
  sections: { sectionId: string; label: string }[]; attachmentCount: number; isOverdue: boolean; stats?: HomeworkStats; mine?: MyHomeworkState;
};
export type SubmissionView = {
  id?: string; studentId: string; studentName: string; rollNumber?: number; sectionLabel: string; status: SubmissionStatus; isLate: boolean; submittedAt?: string;
  content?: string; files: FileRef[]; attempts: number; score?: number; feedback?: string; evaluatedAt?: string; evaluatedBy?: string; canEdit: boolean; submittedByName?: string;
};
export type HomeworkDetail = {
  id: string; title: string; description: string; subjectName: string; teacherName: string; assignedAt: string; dueAt: string; requiresSubmission: boolean;
  allowLateSubmission: boolean; maxScore?: number; sections: { sectionId: string; label: string }[]; attachments: FileRef[]; canEdit: boolean; canEvaluate: boolean;
  isOverdue: boolean; stats?: HomeworkStats; mine?: SubmissionView;
};
export type HomeworkSnapshot = { dueToday: number; overdue: number; pending: number; next: HomeworkListItem[] };
export type HomeworkTarget = { teacherId: string; teacherName: string; subjectId: string; subjectName: string; sectionId: string; classId: string; sectionLabel: string };
export type MaterialItem = { id: string; className: string; subjectName: string; materialType: string; title: string; description?: string; file?: FileRef; linkUrl?: string; uploadedByName: string; createdAt: string };

// ---------------- Examinations (Phase 8) ----------------

export type ResultStatus = "Draft" | "Submitted" | "Approved" | "Published";
export type UpcomingPaper = { examId: string; examName: string; subjectName: string; examDate: string; startTime: string; endTime: string; maxMarks: number };
export type PublishedResult = { examId: string; examName: string; examType: string; endDate: string; weightagePercent: number; percentage: number; grade?: string; passed: boolean; classRank?: number; publishedAt?: string };
export type StudentExams = { studentId: string; studentName: string; upcoming: UpcomingPaper[]; results: PublishedResult[]; weightedPercentage?: number; weightedGrade?: string };
export type ExamSnapshot = { nextPapers: UpcomingPaper[]; latestResult?: PublishedResult };
export type ReportCardView = {
  examId: string; examName: string; sessionName: string; studentId: string; studentName: string; admissionNumber: string; rollNumber?: number; className?: string; sectionName?: string;
  subjects: { subjectId: string; subjectName: string; maxMarks: number; theoryMarks?: number; practicalMarks?: number; total?: number; isAbsent: boolean; isExempt: boolean; grade?: string; passed: boolean; classHighest?: number }[];
  totalObtained: number; totalMax: number; percentage: number; overallGrade?: string; gradeRemark?: string; passed: boolean; failedSubjects: number; classRank?: number; classSize: number;
  presentDays?: number; workingDays?: number; teacherRemarks?: string; principalRemarks?: string; publishedAt?: string;
};
export type SheetListItem = { examId: string; examName: string; paperId: string; sectionId: string; className: string; sectionName: string; subjectName: string; examDate: string; status: ResultStatus; students: number; entered: number; returnReason?: string; canEdit: boolean };
export type MarksSheetView = {
  examName: string; paperId: string; sectionId: string; className: string; sectionName: string; subjectName: string; maxTheoryMarks: number; maxPracticalMarks: number; passingMarks: number;
  status: ResultStatus; returnReason?: string; canEdit: boolean; examPublished: boolean;
  students: { studentId: string; rollNumber?: number; fullName: string; theoryMarks?: number; practicalMarks?: number; isAbsent: boolean; isExempt: boolean; remarks?: string }[];
};

// ---------------- Fees & payslips (Phase 9) ----------------

export type FeeSnapshot = { outstanding: number; overdue: number; nextDueDate?: string | null; nextDueAmount: number; lastPaidAt?: string | null; lastPaidAmount: number };
export type DemandStatus = "Unpaid" | "PartiallyPaid" | "Paid" | "Waived" | "Cancelled" | "CarriedForward";
export type FeeDemand = { id: string; headName: string; description: string; installmentName?: string | null; dueDate: string; gross: number; discount: number; lateFee: number;
  net: number; paid: number; outstanding: number; status: DemandStatus; isOverdue: boolean; sessionName: string };
export type FeePayment = { id: string; receiptId?: string | null; receiptNumber?: string | null; paidAt: string; amount: number; mode: string; isCancelled: boolean; isReversal: boolean; refunded: number };
export type StudentFeeAccount = { studentId: string; studentName: string; className?: string | null; sectionName?: string | null; sessionName?: string | null;
  summary: { gross: number; discount: number; lateFee: number; paid: number; outstanding: number; overdue: number; nextDueDate?: string | null; nextDueAmount: number };
  demands: FeeDemand[]; payments: FeePayment[]; concessions: { id: string; kind: string; type: string; value: number; headName?: string | null; isActive: boolean }[] };
export type MyPayslip = { salaryId: string; year: number; month: number; grossEarnings: number; deductions: number; netPay: number; paidOn?: string | null; isReversed: boolean };

// ----- Phase 10: online payments -----
export type PaymentStatus = "Initiated" | "Pending" | "Success" | "Failed" | "Cancelled" | "Refunded" | "PartiallyRefunded";
export type PayableGroup = { key: string; title: string; dueDate: string; amount: number; isOverdue: boolean; demandIds: string[]; suggestedByDefault: boolean };
export type MyTransaction = { id: string; createdAt: string; amount: number; gateway: string; status: PaymentStatus; receiptNumber?: string | null; receiptId?: string | null; message?: string | null };
export type PayOptions = { enabled: boolean; gateway?: string | null; testMode: boolean; canPay: boolean; reason?: string | null; outstanding: number; overdue: number;
  groups: PayableGroup[]; recent: MyTransaction[] };
export type CheckoutStart = { transactionId: string; gateway: string; amount: number; checkoutUrl: string; expiresAt: string; testMode: boolean };
export type TransactionResult = { transactionId: string; status: PaymentStatus; amount: number; receiptId?: string | null; receiptNumber?: string | null; message?: string | null; needsReview: boolean };

// ----- Phase 11: timetable -----
export type BellSlot = { label: string; start: string; end: string; isBreak: boolean };
export type SubstituteInfo = { id: string; teacherId: string; teacherName: string; originalTeacherId: string; originalTeacherName: string; reason?: string | null };
export type WeekCell = { period: number; label: string; start: string; end: string; timetablePeriodId?: string | null; subjectId?: string | null; subjectCode?: string | null; subject?: string | null;
  teacherId?: string | null; teacher?: string | null; room?: string | null; sectionId?: string | null; section?: string | null; substitute?: SubstituteInfo | null; isCover: boolean; isCoveredByOther: boolean };
export type WeekDay = { date: string; day: string; kind: "working" | "holiday" | "weekend" | "outside-session" | "no-timetable"; holiday?: string | null; isShort: boolean; slots: BellSlot[]; periods: WeekCell[] };
export type WeekView = { kind: "section" | "teacher"; id: string; title: string; subtitle?: string | null; weekStart: string; today: string; days: WeekDay[]; teachingPeriods: number; hasTimetable: boolean };
export type TodayView = { date: string; kind: WeekDay["kind"]; holiday?: string | null; title: string; periods: WeekCell[]; currentPeriod?: number | null; nextPeriod?: number | null; now: string };

// ---------------- Phase 12: communication ----------------
export type AttachmentView = { fileId: string; fileName: string; contentType: string; sizeBytes: number };
export type InboxItem = { id: string; type: string; category: string; title: string; body: string; dataJson?: string | null; createdAt: string; readAt?: string | null };
export type InboxSummary = { notifications: number; notices: number; messages: number; meetingsAwaiting: number };
export type MyNotice = { id: string; title: string; body: string; isCircular: boolean; isUrgent: boolean; requiresAcknowledgement: boolean; publishedAt: string; author: string;
  readAt?: string | null; acknowledgedAt?: string | null; attachments: AttachmentView[]; forStudent?: string | null };
export type ContactView = { userId: string; name: string; role: string; studentId?: string | null; student?: string | null; detail?: string | null; isStaff: boolean; teacherId?: string | null; parentId?: string | null };
export type ThreadListItem = { id: string; subject: string; category: string; otherUserId: string; otherName: string; otherRole: string; studentId?: string | null; student?: string | null;
  lastMessageAt: string; lastMessagePreview: string; unread: number; isResolved: boolean; startedByMe: boolean };
export type MessageView = { id: string; senderUserId: string; senderName: string; mine: boolean; body: string; sentAt: string; readAt?: string | null; attachment?: AttachmentView | null };
export type ThreadView = { id: string; subject: string; category: string; otherUserId: string; otherName: string; otherRole: string; studentId?: string | null; student?: string | null;
  isResolved: boolean; resolvedBy?: string | null; resolvedAt?: string | null; canResolve: boolean; messages: MessageView[] };
export type MeetingView = { id: string; studentId: string; student: string; classLabel?: string | null; parentId: string; parent: string; teacherId: string; teacher: string;
  scheduledAt: string; durationMinutes: number; mode: string; status: string; agenda?: string | null; notes?: string | null; response?: string | null; requestedBy: string;
  awaitingMe: boolean; canCancel: boolean; canComplete: boolean };

// ---------------- Phase 13: library & transport ----------------
export type LoanView = { id: string; bookId: string; title: string; author: string; accessionNumber: string; borrower: string; issuedOn: string; dueOn: string; daysOverdue: number;
  renewals: number; status: "Issued" | "Returned" | "Lost" | "Overdue"; returnedOn?: string | null; fine: number; fineStatus?: string | null; canRenew: boolean };
export type ReservationView = { id: string; bookId: string; title: string; status: "Waiting" | "Ready" | "Fulfilled" | "Cancelled" | "Expired"; createdAt: string; position: number; heldCopy?: string | null; readyUntil?: string | null };
export type FineRow = { returnId: string; title: string; returnedOn: string; daysLate: number; lost: boolean; amount: number; status: string; note?: string | null };
export type MyLibrary = { borrower: string; limit: number; loanDays: number; current: LoanView[]; history: LoanView[]; reservations: ReservationView[]; finesDue: number; fines: FineRow[] };
export type BookListItem = { id: string; title: string; author: string; category?: string | null; language?: string | null; totalCopies: number; availableCopies: number; waiting: number; referenceOnly: boolean };
export type StopView = { id: string; name: string; landmark?: string | null; sequence: number; pickupTime: string; dropTime: string; latitude?: number | null; longitude?: number | null; monthlyFee: number };
export type LiveBus = { vehicle: string; latitude: number; longitude: number; speedKmph?: number | null; lastSeenAt: string; stale: boolean; nearestStopIndex?: number | null; nearestStop?: string | null };
export type MyTransport = { studentId: string; student: string; uses: boolean; route?: string | null; stop?: string | null; landmark?: string | null; direction?: "Pickup" | "Drop" | "Both" | null;
  pickupTime?: string | null; dropTime?: string | null; monthlyFee?: number | null; fromDate?: string | null; toDate?: string | null; vehicle?: string | null; vehicleType?: string | null;
  driver?: string | null; driverMobile?: string | null; attendant?: string | null; attendantMobile?: string | null; stops: StopView[]; myStopId?: string | null; live?: LiveBus | null;
  distanceToStopMeters?: number | null; etaMinutes?: number | null };
