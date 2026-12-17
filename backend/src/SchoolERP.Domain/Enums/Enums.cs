namespace SchoolERP.Domain.Enums;

public enum Board { CBSE = 1, ICSE = 2, StateBoard = 3, Other = 9 }
public enum SchoolLevel { Primary = 1, Secondary = 2, SeniorSecondary = 3 }
public enum Gender { Male = 1, Female = 2, Other = 3 }

public enum SystemRole
{
    SuperAdmin = 1, SchoolAdmin = 2, Principal = 3, Accountant = 4, Cashier = 5,
    Teacher = 6, Parent = 7, Student = 8, Librarian = 9, TransportManager = 10
}

public enum StudentStatus { Active = 1, Promoted = 2, Transferred = 3, Withdrawn = 4, Alumni = 5 }
public enum EmployeeType { Teacher = 1, Staff = 2 }
public enum AttendanceStatus { Present = 1, Absent = 2, Late = 3, Leave = 4, HalfDay = 5, Holiday = 6 }
public enum LeaveStatus { Pending = 1, Approved = 2, Rejected = 3, Cancelled = 4 }
public enum SubmissionStatus { Pending = 1, Submitted = 2, Late = 3, Evaluated = 4, Returned = 5 }
public enum ResultStatus { Draft = 1, Submitted = 2, Approved = 3, Published = 4 }

public enum FeeFrequency { OneTime = 1, Monthly = 2, Quarterly = 3, HalfYearly = 4, Annual = 5, Custom = 6 }
public enum DemandStatus { Unpaid = 1, PartiallyPaid = 2, Paid = 3, Waived = 4, Cancelled = 5, CarriedForward = 6 }
public enum PayrollStatus { Finalized = 1, Paid = 2 }
public enum SalaryComponentKind { Earning = 1, Deduction = 2 }
public enum PaymentMode { Cash = 1, Cheque = 2, Upi = 3, BankTransfer = 4, CreditCard = 5, DebitCard = 6, NetBanking = 7, Razorpay = 8, Cashfree = 9 }
public enum PaymentStatus { Initiated = 1, Pending = 2, Success = 3, Failed = 4, Cancelled = 5, Refunded = 6, PartiallyRefunded = 7 }
public enum PaymentGateway { None = 0, Razorpay = 1, Cashfree = 2 }
public enum DiscountType { Fixed = 1, Percentage = 2 }
public enum ConcessionKind { Sibling = 1, Scholarship = 2, Management = 3, Exemption = 4, StaffWard = 5, Other = 9 }
public enum LateFeeType { Fixed = 1, Percentage = 2, PerDay = 3 }
public enum RefundStatus { Requested = 1, Approved = 2, Rejected = 3, Processing = 4, Completed = 5, Failed = 6 }
public enum RefundReason { Duplicate = 1, Advance = 2, SecurityDeposit = 3, Withdrawal = 4, Adjustment = 5, Other = 9 }
public enum LedgerEntryType { Demand = 1, Payment = 2, Discount = 3, Concession = 4, LateFee = 5, Refund = 6, Adjustment = 7, Reversal = 8, OpeningBalance = 9 }
public enum ReconciliationStatus { Unmatched = 1, Matched = 2, Mismatch = 3, Resolved = 4 }

public enum NotificationChannel { Push = 1, Sms = 2, Email = 3, WhatsApp = 4, InApp = 5 }
public enum DeliveryStatus { Queued = 1, Sent = 2, Delivered = 3, Failed = 4, Read = 5, Skipped = 6 }   // Skipped: nothing to send to (no app installed, no mobile/email, limit reached)
public enum AnnouncementStatus { Draft = 1, Scheduled = 2, Published = 3, Withdrawn = 4 }
public enum AudienceType { School = 1, Class = 2, Section = 3, Individual = 4, Role = 5 }

public enum AdmissionStatus { Enquiry = 1, Submitted = 2, UnderReview = 3, Approved = 4, Rejected = 5, Waitlisted = 6, Enrolled = 7, Withdrawn = 8 }
public enum AdmissionFeeMethod { Online = 1, Counter = 2 }
public enum BookIssueStatus { Issued = 1, Returned = 2, Lost = 3, Overdue = 4 }
public enum CopyStatus { Available = 1, Issued = 2, Lost = 3, Damaged = 4, Withdrawn = 5, OnHold = 6 }
public enum ReservationStatus { Waiting = 1, Ready = 2, Fulfilled = 3, Cancelled = 4, Expired = 5 }
public enum TransportDirection { Pickup = 1, Drop = 2, Both = 3 }
