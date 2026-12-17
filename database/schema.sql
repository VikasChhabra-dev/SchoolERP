CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    migration_id character varying(150) NOT NULL,
    product_version character varying(32) NOT NULL,
    CONSTRAINT pk___ef_migrations_history PRIMARY KEY (migration_id)
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE audit_logs (
        id uuid NOT NULL,
        school_id uuid,
        user_id uuid,
        action character varying(500) NOT NULL,
        entity_type character varying(500) NOT NULL,
        entity_id character varying(500) NOT NULL,
        changes_json jsonb,
        ip_address character varying(500),
        correlation_id character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_audit_logs PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE device_tokens (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        token character varying(500) NOT NULL,
        platform character varying(500) NOT NULL,
        last_seen_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_device_tokens PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE login_histories (
        id uuid NOT NULL,
        user_id uuid,
        identifier character varying(500) NOT NULL,
        succeeded boolean NOT NULL,
        failure_reason character varying(500),
        ip_address character varying(500),
        user_agent character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_login_histories PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE otp_codes (
        id uuid NOT NULL,
        destination character varying(500) NOT NULL,
        purpose character varying(500) NOT NULL,
        code_hash character varying(500) NOT NULL,
        expires_at timestamp with time zone NOT NULL,
        attempts integer NOT NULL,
        consumed_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_otp_codes PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE payment_gateway_events (
        id uuid NOT NULL,
        school_id uuid,
        gateway integer NOT NULL,
        event_id character varying(500) NOT NULL,
        event_type character varying(500) NOT NULL,
        payload_json jsonb NOT NULL,
        signature_valid boolean NOT NULL,
        received_at timestamp with time zone NOT NULL,
        processed_at timestamp with time zone,
        processing_error character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_payment_gateway_events PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE permissions (
        id uuid NOT NULL,
        code character varying(500) NOT NULL,
        module character varying(500) NOT NULL,
        description character varying(500) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_permissions PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE schools (
        id uuid NOT NULL,
        code character varying(500) NOT NULL,
        name character varying(500) NOT NULL,
        board integer NOT NULL,
        affiliation_number character varying(500),
        logo_file_id character varying(500),
        address_line1 character varying(500) NOT NULL,
        address_line2 character varying(500),
        city character varying(500) NOT NULL,
        state character varying(500) NOT NULL,
        postal_code character varying(500) NOT NULL,
        phone character varying(500) NOT NULL,
        email character varying(500) NOT NULL,
        website character varying(500),
        gstin character varying(500),
        time_zone character varying(500) NOT NULL,
        currency_code character varying(3) NOT NULL,
        default_language character varying(500) NOT NULL,
        is_active boolean NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_schools PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE system_settings (
        id uuid NOT NULL,
        key character varying(500) NOT NULL,
        value character varying(500) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_system_settings PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE academic_sessions (
        id uuid NOT NULL,
        name character varying(500) NOT NULL,
        start_date date NOT NULL,
        end_date date NOT NULL,
        is_current boolean NOT NULL,
        is_locked boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_academic_sessions PRIMARY KEY (id),
        CONSTRAINT fk_academic_sessions_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE admission_applications (
        id uuid NOT NULL,
        application_number character varying(500) NOT NULL,
        enquiry_id uuid,
        academic_session_id uuid NOT NULL,
        class_id uuid NOT NULL,
        student_data_json jsonb NOT NULL,
        status integer NOT NULL,
        waitlist_position integer,
        application_fee_payment_id uuid,
        reviewed_by uuid,
        decision_notes character varying(500),
        created_student_id uuid,
        tracking_token character varying(500) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_admission_applications PRIMARY KEY (id),
        CONSTRAINT fk_admission_applications_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE admission_enquiries (
        id uuid NOT NULL,
        student_name character varying(500) NOT NULL,
        parent_name character varying(500) NOT NULL,
        mobile character varying(500) NOT NULL,
        email character varying(500),
        class_sought character varying(500) NOT NULL,
        message character varying(500),
        status character varying(500) NOT NULL,
        source character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_admission_enquiries PRIMARY KEY (id),
        CONSTRAINT fk_admission_enquiries_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE announcements (
        id uuid NOT NULL,
        title character varying(500) NOT NULL,
        body text NOT NULL,
        audience integer NOT NULL,
        audience_ids_json character varying(500),
        is_circular boolean NOT NULL,
        attachment_file_id uuid,
        publish_at timestamp with time zone NOT NULL,
        expires_at timestamp with time zone,
        published_by uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_announcements PRIMARY KEY (id),
        CONSTRAINT fk_announcements_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE bank_reconciliations (
        id uuid NOT NULL,
        gateway integer NOT NULL,
        settlement_date date NOT NULL,
        settlement_id character varying(500),
        gateway_payment_id character varying(500) NOT NULL,
        gateway_amount numeric(18,2) NOT NULL,
        gateway_fee numeric(18,2) NOT NULL,
        school_recorded_amount numeric(18,2),
        fee_payment_id uuid,
        status integer NOT NULL,
        notes character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_bank_reconciliations PRIMARY KEY (id),
        CONSTRAINT fk_bank_reconciliations_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE behavioural_remarks (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        teacher_id uuid NOT NULL,
        date date NOT NULL,
        category character varying(500) NOT NULL,
        remark character varying(500) NOT NULL,
        visible_to_parent boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_behavioural_remarks PRIMARY KEY (id),
        CONSTRAINT fk_behavioural_remarks_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE branches (
        id uuid NOT NULL,
        code character varying(500) NOT NULL,
        name character varying(500) NOT NULL,
        address character varying(500),
        phone character varying(500),
        is_main boolean NOT NULL,
        is_active boolean NOT NULL,
        school_id1 uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_branches PRIMARY KEY (id),
        CONSTRAINT fk_branches_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_branches_schools_school_id1 FOREIGN KEY (school_id1) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE cashier_collections (
        id uuid NOT NULL,
        cashier_user_id uuid NOT NULL,
        business_date date NOT NULL,
        opened_at timestamp with time zone NOT NULL,
        closed_at timestamp with time zone,
        opening_balance numeric(18,2) NOT NULL,
        system_cash_total numeric(18,2) NOT NULL,
        system_non_cash_total numeric(18,2) NOT NULL,
        declared_closing_cash numeric(18,2),
        variance numeric(18,2),
        currency_code character varying(500) NOT NULL,
        verified_by uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_cashier_collections PRIMARY KEY (id),
        CONSTRAINT fk_cashier_collections_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE classes (
        id uuid NOT NULL,
        branch_id uuid,
        name character varying(500) NOT NULL,
        display_order integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_classes PRIMARY KEY (id),
        CONSTRAINT fk_classes_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE drivers (
        id uuid NOT NULL,
        full_name character varying(500) NOT NULL,
        mobile character varying(500) NOT NULL,
        license_number character varying(500) NOT NULL,
        license_valid_till date NOT NULL,
        attendant_name character varying(500),
        attendant_mobile character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_drivers PRIMARY KEY (id),
        CONSTRAINT fk_drivers_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE employee_attendance (
        id uuid NOT NULL,
        employee_id uuid NOT NULL,
        employee_type integer NOT NULL,
        date date NOT NULL,
        status integer NOT NULL,
        check_in time without time zone,
        check_out time without time zone,
        source character varying(500),
        remarks character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_employee_attendance PRIMARY KEY (id),
        CONSTRAINT fk_employee_attendance_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE employee_leaves (
        id uuid NOT NULL,
        employee_id uuid NOT NULL,
        employee_type integer NOT NULL,
        leave_type character varying(500) NOT NULL,
        from_date date NOT NULL,
        to_date date NOT NULL,
        reason character varying(500) NOT NULL,
        status integer NOT NULL,
        approved_by uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_employee_leaves PRIMARY KEY (id),
        CONSTRAINT fk_employee_leaves_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE employee_salaries (
        id uuid NOT NULL,
        employee_id uuid NOT NULL,
        employee_type integer NOT NULL,
        year integer NOT NULL,
        month integer NOT NULL,
        basic numeric(18,2) NOT NULL,
        allowances numeric(18,2) NOT NULL,
        deductions numeric(18,2) NOT NULL,
        net_pay numeric(18,2) NOT NULL,
        currency_code character varying(500) NOT NULL,
        paid_on date,
        payment_reference character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_employee_salaries PRIMARY KEY (id),
        CONSTRAINT fk_employee_salaries_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE events (
        id uuid NOT NULL,
        title character varying(500) NOT NULL,
        description character varying(500),
        starts_at timestamp with time zone NOT NULL,
        ends_at timestamp with time zone NOT NULL,
        location character varying(500),
        audience integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_events PRIMARY KEY (id),
        CONSTRAINT fk_events_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE examinations (
        id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        name character varying(500) NOT NULL,
        exam_type character varying(500) NOT NULL,
        start_date date NOT NULL,
        end_date date NOT NULL,
        weightage_percent numeric(18,2) NOT NULL,
        grade_configuration_id uuid,
        result_status integer NOT NULL,
        published_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_examinations PRIMARY KEY (id),
        CONSTRAINT fk_examinations_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_adjustments (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        fee_demand_id uuid,
        amount numeric(18,2) NOT NULL,
        currency_code character varying(500) NOT NULL,
        reason character varying(500) NOT NULL,
        approved_by uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_adjustments PRIMARY KEY (id),
        CONSTRAINT fk_fee_adjustments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_audit_logs (
        id uuid NOT NULL,
        action character varying(500) NOT NULL,
        entity_type character varying(500) NOT NULL,
        entity_id uuid NOT NULL,
        performed_by uuid NOT NULL,
        before_json jsonb,
        after_json jsonb,
        ip_address character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_audit_logs PRIMARY KEY (id),
        CONSTRAINT fk_fee_audit_logs_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_categories (
        id uuid NOT NULL,
        code character varying(500) NOT NULL,
        name character varying(500) NOT NULL,
        is_refundable boolean NOT NULL,
        is_optional boolean NOT NULL,
        display_order integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_fee_categories PRIMARY KEY (id),
        CONSTRAINT fk_fee_categories_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_discounts (
        id uuid NOT NULL,
        name character varying(500) NOT NULL,
        kind integer NOT NULL,
        type integer NOT NULL,
        value numeric(18,2) NOT NULL,
        applicable_category_ids_json character varying(500),
        is_active boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_fee_discounts PRIMARY KEY (id),
        CONSTRAINT fk_fee_discounts_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE file_attachments (
        id uuid NOT NULL,
        storage_key character varying(500) NOT NULL,
        file_name character varying(500) NOT NULL,
        content_type character varying(500) NOT NULL,
        size_bytes bigint NOT NULL,
        sha256 character varying(500) NOT NULL,
        owner_entity_type character varying(500) NOT NULL,
        owner_entity_id uuid,
        malware_scanned boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_file_attachments PRIMARY KEY (id),
        CONSTRAINT fk_file_attachments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE grade_configurations (
        id uuid NOT NULL,
        name character varying(500) NOT NULL,
        board integer NOT NULL,
        bands_json jsonb NOT NULL,
        is_default boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_grade_configurations PRIMARY KEY (id),
        CONSTRAINT fk_grade_configurations_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE holidays (
        id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        name character varying(500) NOT NULL,
        from_date date NOT NULL,
        to_date date NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_holidays PRIMARY KEY (id),
        CONSTRAINT fk_holidays_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE late_fee_exemptions (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        fee_demand_id uuid,
        reason character varying(500) NOT NULL,
        approved_by uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_late_fee_exemptions PRIMARY KEY (id),
        CONSTRAINT fk_late_fee_exemptions_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE late_fee_rules (
        id uuid NOT NULL,
        name character varying(500) NOT NULL,
        type integer NOT NULL,
        value numeric(18,2) NOT NULL,
        grace_period_days integer NOT NULL,
        maximum_amount numeric(18,2),
        is_active boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_late_fee_rules PRIMARY KEY (id),
        CONSTRAINT fk_late_fee_rules_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE learning_materials (
        id uuid NOT NULL,
        class_id uuid NOT NULL,
        subject_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        material_type character varying(500) NOT NULL,
        title character varying(500) NOT NULL,
        description character varying(500),
        file_attachment_id uuid,
        uploaded_by uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_learning_materials PRIMARY KEY (id),
        CONSTRAINT fk_learning_materials_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE library_books (
        id uuid NOT NULL,
        isbn character varying(500),
        title character varying(500) NOT NULL,
        author character varying(500) NOT NULL,
        publisher character varying(500),
        category character varying(500),
        edition character varying(500),
        shelf_location character varying(500),
        total_copies integer NOT NULL,
        available_copies integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_library_books PRIMARY KEY (id),
        CONSTRAINT ck_library_books_copies CHECK (available_copies >= 0 AND available_copies <= total_copies),
        CONSTRAINT fk_library_books_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE messages (
        id uuid NOT NULL,
        thread_id uuid NOT NULL,
        sender_user_id uuid NOT NULL,
        recipient_user_id uuid NOT NULL,
        student_context_id uuid,
        category character varying(500) NOT NULL,
        body character varying(4000) NOT NULL,
        read_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_messages PRIMARY KEY (id),
        CONSTRAINT fk_messages_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE notifications (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        type character varying(500) NOT NULL,
        title character varying(500) NOT NULL,
        body character varying(500) NOT NULL,
        data_json character varying(500),
        read_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_notifications PRIMARY KEY (id),
        CONSTRAINT fk_notifications_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE parent_teacher_meetings (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        parent_id uuid NOT NULL,
        teacher_id uuid NOT NULL,
        scheduled_at timestamp with time zone NOT NULL,
        duration_minutes integer NOT NULL,
        status character varying(500) NOT NULL,
        agenda character varying(500),
        notes character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_parent_teacher_meetings PRIMARY KEY (id),
        CONSTRAINT fk_parent_teacher_meetings_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE parents (
        id uuid NOT NULL,
        user_id uuid,
        full_name character varying(500) NOT NULL,
        mobile character varying(500) NOT NULL,
        alternate_mobile character varying(500),
        email character varying(500),
        occupation character varying(500),
        address character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_parents PRIMARY KEY (id),
        CONSTRAINT fk_parents_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE payment_gateway_configs (
        id uuid NOT NULL,
        gateway integer NOT NULL,
        is_enabled boolean NOT NULL,
        is_default boolean NOT NULL,
        is_test_mode boolean NOT NULL,
        key_id character varying(500) NOT NULL,
        encrypted_secret character varying(2000) NOT NULL,
        encrypted_webhook_secret character varying(2000) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_payment_gateway_configs PRIMARY KEY (id),
        CONSTRAINT fk_payment_gateway_configs_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE payment_transactions (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        initiated_by_user_id uuid NOT NULL,
        gateway integer NOT NULL,
        gateway_order_id character varying(500) NOT NULL,
        gateway_payment_id character varying(500),
        amount numeric(18,2) NOT NULL,
        currency_code character varying(500) NOT NULL,
        status integer NOT NULL,
        demand_ids_json jsonb NOT NULL,
        failure_reason character varying(500),
        verified_at timestamp with time zone,
        attempt_count integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_payment_transactions PRIMARY KEY (id),
        CONSTRAINT fk_payment_transactions_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE receipt_sequences (
        id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        prefix character varying(500) NOT NULL,
        next_value bigint NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_receipt_sequences PRIMARY KEY (id),
        CONSTRAINT fk_receipt_sequences_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE roles (
        id uuid NOT NULL,
        name character varying(500) NOT NULL,
        normalized_name character varying(500) NOT NULL,
        is_system boolean NOT NULL,
        description character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_roles PRIMARY KEY (id),
        CONSTRAINT fk_roles_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE school_settings (
        id uuid NOT NULL,
        key character varying(500) NOT NULL,
        value jsonb NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_school_settings PRIMARY KEY (id),
        CONSTRAINT fk_school_settings_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE staff (
        id uuid NOT NULL,
        department character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        user_id uuid,
        branch_id uuid,
        employee_code character varying(500) NOT NULL,
        full_name character varying(500) NOT NULL,
        gender integer NOT NULL,
        date_of_birth date,
        mobile character varying(500) NOT NULL,
        email character varying(500),
        joining_date date NOT NULL,
        relieving_date date,
        designation character varying(500),
        qualification character varying(500),
        photo_file_id character varying(500),
        is_active boolean NOT NULL,
        CONSTRAINT pk_staff PRIMARY KEY (id),
        CONSTRAINT fk_staff_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE student_fee_ledgers (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        entry_date timestamp with time zone NOT NULL,
        entry_type integer NOT NULL,
        debit numeric(18,2) NOT NULL,
        credit numeric(18,2) NOT NULL,
        currency_code character varying(500) NOT NULL,
        reference_type character varying(500) NOT NULL,
        reference_id uuid NOT NULL,
        reversal_of_entry_id uuid,
        narration character varying(500) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_student_fee_ledgers PRIMARY KEY (id),
        CONSTRAINT ck_ledger_one_side CHECK ((debit >= 0 AND credit >= 0) AND (debit = 0 OR credit = 0)),
        CONSTRAINT fk_student_fee_ledgers_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE students (
        id uuid NOT NULL,
        user_id uuid,
        branch_id uuid,
        admission_number character varying(500) NOT NULL,
        admission_date date NOT NULL,
        first_name character varying(500) NOT NULL,
        last_name character varying(500),
        date_of_birth date NOT NULL,
        gender integer NOT NULL,
        blood_group character varying(500),
        photo_file_id character varying(500),
        address character varying(500),
        previous_school character varying(500),
        status integer NOT NULL,
        withdrawn_on date,
        withdrawal_reason character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_students PRIMARY KEY (id),
        CONSTRAINT fk_students_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE subjects (
        id uuid NOT NULL,
        code character varying(500) NOT NULL,
        name character varying(500) NOT NULL,
        has_practical boolean NOT NULL,
        is_elective boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_subjects PRIMARY KEY (id),
        CONSTRAINT fk_subjects_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE teachers (
        id uuid NOT NULL,
        specialization character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        user_id uuid,
        branch_id uuid,
        employee_code character varying(500) NOT NULL,
        full_name character varying(500) NOT NULL,
        gender integer NOT NULL,
        date_of_birth date,
        mobile character varying(500) NOT NULL,
        email character varying(500),
        joining_date date NOT NULL,
        relieving_date date,
        designation character varying(500),
        qualification character varying(500),
        photo_file_id character varying(500),
        is_active boolean NOT NULL,
        CONSTRAINT pk_teachers PRIMARY KEY (id),
        CONSTRAINT fk_teachers_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE users (
        id uuid NOT NULL,
        school_id uuid,
        email character varying(500),
        normalized_email character varying(500),
        mobile character varying(500),
        password_hash character varying(500) NOT NULL,
        full_name character varying(500) NOT NULL,
        preferred_language character varying(500) NOT NULL,
        is_active boolean NOT NULL,
        email_verified boolean NOT NULL,
        mobile_verified boolean NOT NULL,
        failed_login_count integer NOT NULL,
        lockout_ends_at timestamp with time zone,
        last_login_at timestamp with time zone,
        security_stamp character varying(500) NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_users PRIMARY KEY (id),
        CONSTRAINT fk_users_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE vehicles (
        id uuid NOT NULL,
        registration_number character varying(500) NOT NULL,
        model character varying(500),
        capacity integer NOT NULL,
        fitness_valid_till date,
        insurance_valid_till date,
        gps_device_id character varying(500),
        is_active boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_vehicles PRIMARY KEY (id),
        CONSTRAINT fk_vehicles_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_structures (
        id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        class_id uuid NOT NULL,
        section_id uuid,
        name character varying(500) NOT NULL,
        is_active boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_fee_structures PRIMARY KEY (id),
        CONSTRAINT fk_fee_structures_academic_sessions_academic_session_id FOREIGN KEY (academic_session_id) REFERENCES academic_sessions (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_structures_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE admission_documents (
        id uuid NOT NULL,
        admission_application_id uuid NOT NULL,
        document_type character varying(500) NOT NULL,
        file_attachment_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_admission_documents PRIMARY KEY (id),
        CONSTRAINT fk_admission_documents_admission_applications_admission_applic FOREIGN KEY (admission_application_id) REFERENCES admission_applications (id) ON DELETE RESTRICT,
        CONSTRAINT fk_admission_documents_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE sections (
        id uuid NOT NULL,
        class_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        name character varying(500) NOT NULL,
        capacity integer NOT NULL,
        class_teacher_id uuid,
        room_number character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_sections PRIMARY KEY (id),
        CONSTRAINT fk_sections_academic_sessions_academic_session_id FOREIGN KEY (academic_session_id) REFERENCES academic_sessions (id) ON DELETE RESTRICT,
        CONSTRAINT fk_sections_classes_class_id FOREIGN KEY (class_id) REFERENCES classes (id) ON DELETE RESTRICT,
        CONSTRAINT fk_sections_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE book_issues (
        id uuid NOT NULL,
        library_book_id uuid NOT NULL,
        borrower_user_id uuid NOT NULL,
        student_id uuid,
        issued_on date NOT NULL,
        due_on date NOT NULL,
        status integer NOT NULL,
        issued_by uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_book_issues PRIMARY KEY (id),
        CONSTRAINT fk_book_issues_library_books_library_book_id FOREIGN KEY (library_book_id) REFERENCES library_books (id) ON DELETE RESTRICT,
        CONSTRAINT fk_book_issues_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE notification_logs (
        id uuid NOT NULL,
        notification_id uuid NOT NULL,
        channel integer NOT NULL,
        destination character varying(500) NOT NULL,
        status integer NOT NULL,
        provider_message_id character varying(500),
        error character varying(500),
        attempts integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_notification_logs PRIMARY KEY (id),
        CONSTRAINT fk_notification_logs_notifications_notification_id FOREIGN KEY (notification_id) REFERENCES notifications (id) ON DELETE RESTRICT,
        CONSTRAINT fk_notification_logs_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE role_permissions (
        id uuid NOT NULL,
        role_id uuid NOT NULL,
        permission_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_role_permissions PRIMARY KEY (id),
        CONSTRAINT fk_role_permissions_permissions_permission_id FOREIGN KEY (permission_id) REFERENCES permissions (id) ON DELETE RESTRICT,
        CONSTRAINT fk_role_permissions_roles_role_id FOREIGN KEY (role_id) REFERENCES roles (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_concessions (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        fee_discount_id uuid,
        kind integer NOT NULL,
        type integer NOT NULL,
        value numeric(18,2) NOT NULL,
        fee_category_id uuid,
        reason character varying(500) NOT NULL,
        approved_by uuid NOT NULL,
        is_active boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_concessions PRIMARY KEY (id),
        CONSTRAINT fk_fee_concessions_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_concessions_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_demands (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        fee_installment_id uuid,
        fee_category_id uuid NOT NULL,
        gross_amount numeric(18,2) NOT NULL,
        discount_amount numeric(18,2) NOT NULL,
        late_fee_amount numeric(18,2) NOT NULL,
        paid_amount numeric(18,2) NOT NULL,
        currency_code character varying(3) NOT NULL,
        due_date date NOT NULL,
        status integer NOT NULL,
        is_carry_forward boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_demands PRIMARY KEY (id),
        CONSTRAINT ck_fee_demands_amounts_non_negative CHECK (gross_amount >= 0 AND discount_amount >= 0 AND late_fee_amount >= 0 AND paid_amount >= 0),
        CONSTRAINT ck_fee_demands_not_overpaid CHECK (paid_amount <= gross_amount - discount_amount + late_fee_amount),
        CONSTRAINT fk_fee_demands_fee_categories_fee_category_id FOREIGN KEY (fee_category_id) REFERENCES fee_categories (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_demands_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_demands_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_payments (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        amount numeric(18,2) NOT NULL,
        currency_code character varying(500) NOT NULL,
        mode integer NOT NULL,
        status integer NOT NULL,
        paid_at timestamp with time zone NOT NULL,
        instrument_number character varying(500),
        bank_name character varying(500),
        payment_transaction_id uuid,
        collected_by_user_id uuid,
        cashier_collection_id uuid,
        idempotency_key character varying(500) NOT NULL,
        reversal_of_payment_id uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_payments PRIMARY KEY (id),
        CONSTRAINT ck_fee_payments_amount_nonzero CHECK (amount <> 0),
        CONSTRAINT fk_fee_payments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_payments_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE leave_applications (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        applied_by_user_id uuid NOT NULL,
        from_date date NOT NULL,
        to_date date NOT NULL,
        reason character varying(500) NOT NULL,
        status integer NOT NULL,
        reviewed_by uuid,
        review_comment character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_leave_applications PRIMARY KEY (id),
        CONSTRAINT fk_leave_applications_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_leave_applications_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE parent_student_mappings (
        id uuid NOT NULL,
        parent_id uuid NOT NULL,
        student_id uuid NOT NULL,
        relationship character varying(500) NOT NULL,
        is_primary_contact boolean NOT NULL,
        can_pay_fees boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_parent_student_mappings PRIMARY KEY (id),
        CONSTRAINT fk_parent_student_mappings_parents_parent_id FOREIGN KEY (parent_id) REFERENCES parents (id) ON DELETE RESTRICT,
        CONSTRAINT fk_parent_student_mappings_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_parent_student_mappings_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE report_cards (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        examination_id uuid NOT NULL,
        total_obtained numeric(18,2) NOT NULL,
        total_max numeric(18,2) NOT NULL,
        percentage numeric(18,2) NOT NULL,
        overall_grade character varying(500),
        class_rank integer,
        teacher_remarks character varying(500),
        principal_remarks character varying(500),
        pdf_file_id uuid,
        generated_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_report_cards PRIMARY KEY (id),
        CONSTRAINT fk_report_cards_examinations_examination_id FOREIGN KEY (examination_id) REFERENCES examinations (id) ON DELETE RESTRICT,
        CONSTRAINT fk_report_cards_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_report_cards_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE student_attendance (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        section_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        date date NOT NULL,
        status integer NOT NULL,
        arrival_time time without time zone,
        remarks character varying(500),
        marked_by_teacher_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_student_attendance PRIMARY KEY (id),
        CONSTRAINT fk_student_attendance_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_attendance_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE student_documents (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        document_type character varying(500) NOT NULL,
        file_attachment_id uuid NOT NULL,
        is_verified boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_student_documents PRIMARY KEY (id),
        CONSTRAINT fk_student_documents_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_documents_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE class_subjects (
        id uuid NOT NULL,
        class_id uuid NOT NULL,
        subject_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        periods_per_week integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_class_subjects PRIMARY KEY (id),
        CONSTRAINT fk_class_subjects_classes_class_id FOREIGN KEY (class_id) REFERENCES classes (id) ON DELETE RESTRICT,
        CONSTRAINT fk_class_subjects_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_class_subjects_subjects_subject_id FOREIGN KEY (subject_id) REFERENCES subjects (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE examination_subjects (
        id uuid NOT NULL,
        examination_id uuid NOT NULL,
        class_id uuid NOT NULL,
        subject_id uuid NOT NULL,
        exam_date date NOT NULL,
        start_time time without time zone NOT NULL,
        end_time time without time zone NOT NULL,
        max_theory_marks numeric(18,2) NOT NULL,
        max_practical_marks numeric(18,2) NOT NULL,
        passing_marks numeric(18,2) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_examination_subjects PRIMARY KEY (id),
        CONSTRAINT fk_examination_subjects_examinations_examination_id FOREIGN KEY (examination_id) REFERENCES examinations (id) ON DELETE RESTRICT,
        CONSTRAINT fk_examination_subjects_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_examination_subjects_subjects_subject_id FOREIGN KEY (subject_id) REFERENCES subjects (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE homework (
        id uuid NOT NULL,
        subject_id uuid NOT NULL,
        teacher_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        title character varying(500) NOT NULL,
        description character varying(8000) NOT NULL,
        assigned_at timestamp with time zone NOT NULL,
        due_at timestamp with time zone NOT NULL,
        requires_submission boolean NOT NULL,
        max_score numeric(18,2),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_homework PRIMARY KEY (id),
        CONSTRAINT fk_homework_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_homework_subjects_subject_id FOREIGN KEY (subject_id) REFERENCES subjects (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE refresh_tokens (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        token_hash character varying(500) NOT NULL,
        family_id uuid NOT NULL,
        expires_at timestamp with time zone NOT NULL,
        revoked_at timestamp with time zone,
        replaced_by_token_id uuid,
        device_info character varying(500),
        ip_address character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_refresh_tokens PRIMARY KEY (id),
        CONSTRAINT fk_refresh_tokens_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE user_roles (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        role_id uuid NOT NULL,
        branch_id uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_user_roles PRIMARY KEY (id),
        CONSTRAINT fk_user_roles_roles_role_id FOREIGN KEY (role_id) REFERENCES roles (id) ON DELETE RESTRICT,
        CONSTRAINT fk_user_roles_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_user_roles_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE transport_routes (
        id uuid NOT NULL,
        name character varying(500) NOT NULL,
        vehicle_id uuid,
        driver_id uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_transport_routes PRIMARY KEY (id),
        CONSTRAINT fk_transport_routes_drivers_driver_id FOREIGN KEY (driver_id) REFERENCES drivers (id) ON DELETE RESTRICT,
        CONSTRAINT fk_transport_routes_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_transport_routes_vehicles_vehicle_id FOREIGN KEY (vehicle_id) REFERENCES vehicles (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_installments (
        id uuid NOT NULL,
        fee_structure_id uuid NOT NULL,
        name character varying(500) NOT NULL,
        sequence integer NOT NULL,
        due_date date NOT NULL,
        grace_period_days integer NOT NULL,
        share_percent numeric(18,2) NOT NULL,
        late_fee_rule_id uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_installments PRIMARY KEY (id),
        CONSTRAINT fk_fee_installments_fee_structures_fee_structure_id FOREIGN KEY (fee_structure_id) REFERENCES fee_structures (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_installments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_structure_items (
        id uuid NOT NULL,
        fee_structure_id uuid NOT NULL,
        fee_category_id uuid NOT NULL,
        amount numeric(18,2) NOT NULL,
        currency_code character varying(500) NOT NULL,
        frequency integer NOT NULL,
        is_optional boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_structure_items PRIMARY KEY (id),
        CONSTRAINT fk_fee_structure_items_fee_categories_fee_category_id FOREIGN KEY (fee_category_id) REFERENCES fee_categories (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_structure_items_fee_structures_fee_structure_id FOREIGN KEY (fee_structure_id) REFERENCES fee_structures (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_structure_items_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE student_fee_assignments (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        fee_structure_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        optional_category_ids_json character varying(500),
        is_active boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_student_fee_assignments PRIMARY KEY (id),
        CONSTRAINT fk_student_fee_assignments_fee_structures_fee_structure_id FOREIGN KEY (fee_structure_id) REFERENCES fee_structures (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_fee_assignments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_fee_assignments_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE student_enrollments (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        section_id uuid NOT NULL,
        roll_number integer,
        enrolled_on date NOT NULL,
        left_on date,
        is_current boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_student_enrollments PRIMARY KEY (id),
        CONSTRAINT fk_student_enrollments_academic_sessions_academic_session_id FOREIGN KEY (academic_session_id) REFERENCES academic_sessions (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_enrollments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_enrollments_sections_section_id FOREIGN KEY (section_id) REFERENCES sections (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_enrollments_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE teacher_assignments (
        id uuid NOT NULL,
        teacher_id uuid NOT NULL,
        section_id uuid NOT NULL,
        subject_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_teacher_assignments PRIMARY KEY (id),
        CONSTRAINT fk_teacher_assignments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_teacher_assignments_sections_section_id FOREIGN KEY (section_id) REFERENCES sections (id) ON DELETE RESTRICT,
        CONSTRAINT fk_teacher_assignments_subjects_subject_id FOREIGN KEY (subject_id) REFERENCES subjects (id) ON DELETE RESTRICT,
        CONSTRAINT fk_teacher_assignments_teachers_teacher_id FOREIGN KEY (teacher_id) REFERENCES teachers (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE timetables (
        id uuid NOT NULL,
        section_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        effective_from date NOT NULL,
        effective_to date,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_timetables PRIMARY KEY (id),
        CONSTRAINT fk_timetables_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_timetables_sections_section_id FOREIGN KEY (section_id) REFERENCES sections (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE book_returns (
        id uuid NOT NULL,
        book_issue_id uuid NOT NULL,
        returned_on date NOT NULL,
        fine_amount numeric(18,2) NOT NULL,
        fine_paid boolean NOT NULL,
        condition character varying(500),
        received_by uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_book_returns PRIMARY KEY (id),
        CONSTRAINT fk_book_returns_book_issues_book_issue_id FOREIGN KEY (book_issue_id) REFERENCES book_issues (id) ON DELETE RESTRICT,
        CONSTRAINT fk_book_returns_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_payment_allocations (
        id uuid NOT NULL,
        fee_payment_id uuid NOT NULL,
        fee_demand_id uuid NOT NULL,
        amount numeric(18,2) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_payment_allocations PRIMARY KEY (id),
        CONSTRAINT fk_fee_payment_allocations_fee_demands_fee_demand_id FOREIGN KEY (fee_demand_id) REFERENCES fee_demands (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_payment_allocations_fee_payments_fee_payment_id FOREIGN KEY (fee_payment_id) REFERENCES fee_payments (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_payment_allocations_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_receipts (
        id uuid NOT NULL,
        receipt_number character varying(500) NOT NULL,
        fee_payment_id uuid NOT NULL,
        student_id uuid NOT NULL,
        issued_at timestamp with time zone NOT NULL,
        amount numeric(18,2) NOT NULL,
        balance_after numeric(18,2) NOT NULL,
        currency_code character varying(500) NOT NULL,
        snapshot_json jsonb NOT NULL,
        pdf_file_id uuid,
        is_cancelled boolean NOT NULL,
        cancelled_by uuid,
        cancellation_reason character varying(500),
        duplicate_print_count integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_receipts PRIMARY KEY (id),
        CONSTRAINT fk_fee_receipts_fee_payments_fee_payment_id FOREIGN KEY (fee_payment_id) REFERENCES fee_payments (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_receipts_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE fee_refunds (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        fee_payment_id uuid NOT NULL,
        amount numeric(18,2) NOT NULL,
        currency_code character varying(500) NOT NULL,
        reason integer NOT NULL,
        notes character varying(500) NOT NULL,
        status integer NOT NULL,
        requested_by uuid NOT NULL,
        approved_by uuid,
        approved_at timestamp with time zone,
        gateway_refund_id character varying(500),
        completed_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_fee_refunds PRIMARY KEY (id),
        CONSTRAINT ck_fee_refunds_amount_positive CHECK (amount > 0),
        CONSTRAINT fk_fee_refunds_fee_payments_fee_payment_id FOREIGN KEY (fee_payment_id) REFERENCES fee_payments (id) ON DELETE RESTRICT,
        CONSTRAINT fk_fee_refunds_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE attendance_logs (
        id uuid NOT NULL,
        student_attendance_id uuid NOT NULL,
        previous_status integer NOT NULL,
        new_status integer NOT NULL,
        reason character varying(500) NOT NULL,
        changed_by uuid NOT NULL,
        authorized_by uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_attendance_logs PRIMARY KEY (id),
        CONSTRAINT fk_attendance_logs_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_attendance_logs_student_attendance_student_attendance_id FOREIGN KEY (student_attendance_id) REFERENCES student_attendance (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE student_marks (
        id uuid NOT NULL,
        examination_subject_id uuid NOT NULL,
        student_id uuid NOT NULL,
        theory_marks numeric(18,2),
        practical_marks numeric(18,2),
        is_absent boolean NOT NULL,
        grade character varying(500),
        remarks character varying(500),
        status integer NOT NULL,
        entered_by_teacher_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_student_marks PRIMARY KEY (id),
        CONSTRAINT fk_student_marks_examination_subjects_examination_subject_id FOREIGN KEY (examination_subject_id) REFERENCES examination_subjects (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_marks_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_marks_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE assignments (
        id uuid NOT NULL,
        homework_id uuid NOT NULL,
        section_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_assignments PRIMARY KEY (id),
        CONSTRAINT fk_assignments_homework_homework_id FOREIGN KEY (homework_id) REFERENCES homework (id) ON DELETE RESTRICT,
        CONSTRAINT fk_assignments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_assignments_sections_section_id FOREIGN KEY (section_id) REFERENCES sections (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE transport_stops (
        id uuid NOT NULL,
        transport_route_id uuid NOT NULL,
        name character varying(500) NOT NULL,
        sequence integer NOT NULL,
        pickup_time time without time zone NOT NULL,
        drop_time time without time zone NOT NULL,
        latitude numeric(18,2),
        longitude numeric(18,2),
        monthly_fee numeric(18,2) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_transport_stops PRIMARY KEY (id),
        CONSTRAINT fk_transport_stops_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_transport_stops_transport_routes_transport_route_id FOREIGN KEY (transport_route_id) REFERENCES transport_routes (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE timetable_periods (
        id uuid NOT NULL,
        timetable_id uuid NOT NULL,
        day integer NOT NULL,
        period_number integer NOT NULL,
        start_time time without time zone NOT NULL,
        end_time time without time zone NOT NULL,
        is_break boolean NOT NULL,
        subject_id uuid,
        teacher_id uuid,
        room character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_timetable_periods PRIMARY KEY (id),
        CONSTRAINT fk_timetable_periods_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_timetable_periods_timetables_timetable_id FOREIGN KEY (timetable_id) REFERENCES timetables (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE assignment_submissions (
        id uuid NOT NULL,
        assignment_id uuid NOT NULL,
        student_id uuid NOT NULL,
        submitted_at timestamp with time zone,
        content character varying(8000),
        status integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_assignment_submissions PRIMARY KEY (id),
        CONSTRAINT fk_assignment_submissions_assignments_assignment_id FOREIGN KEY (assignment_id) REFERENCES assignments (id) ON DELETE RESTRICT,
        CONSTRAINT fk_assignment_submissions_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_assignment_submissions_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE student_transport_mappings (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        transport_stop_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        direction integer NOT NULL,
        from_date date NOT NULL,
        to_date date,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_student_transport_mappings PRIMARY KEY (id),
        CONSTRAINT fk_student_transport_mappings_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_transport_mappings_students_student_id FOREIGN KEY (student_id) REFERENCES students (id) ON DELETE RESTRICT,
        CONSTRAINT fk_student_transport_mappings_transport_stops_transport_stop_id FOREIGN KEY (transport_stop_id) REFERENCES transport_stops (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE substitute_assignments (
        id uuid NOT NULL,
        timetable_period_id uuid NOT NULL,
        date date NOT NULL,
        original_teacher_id uuid NOT NULL,
        substitute_teacher_id uuid NOT NULL,
        reason character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_substitute_assignments PRIMARY KEY (id),
        CONSTRAINT fk_substitute_assignments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_substitute_assignments_timetable_periods_timetable_period_id FOREIGN KEY (timetable_period_id) REFERENCES timetable_periods (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE TABLE assignment_evaluations (
        id uuid NOT NULL,
        submission_id uuid NOT NULL,
        evaluated_by_teacher_id uuid NOT NULL,
        score numeric(18,2),
        feedback character varying(4000),
        evaluated_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_assignment_evaluations PRIMARY KEY (id),
        CONSTRAINT fk_assignment_evaluations_assignment_submissions_submission_id FOREIGN KEY (submission_id) REFERENCES assignment_submissions (id) ON DELETE RESTRICT,
        CONSTRAINT fk_assignment_evaluations_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_academic_sessions_school_id_name ON academic_sessions (school_id, name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_academic_sessions_one_current ON academic_sessions (school_id) WHERE is_current = true AND is_deleted = false;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_admission_applications_school_id ON admission_applications (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_admission_applications_school_id_application_number ON admission_applications (school_id, application_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_admission_applications_tracking_token ON admission_applications (tracking_token);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_admission_documents_admission_application_id ON admission_documents (admission_application_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_admission_documents_school_id ON admission_documents (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_admission_enquiries_school_id ON admission_enquiries (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_announcements_school_id ON announcements (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_assignment_evaluations_school_id ON assignment_evaluations (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_assignment_evaluations_submission_id ON assignment_evaluations (submission_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_assignment_submissions_assignment_id_student_id ON assignment_submissions (assignment_id, student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_assignment_submissions_school_id ON assignment_submissions (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_assignment_submissions_student_id ON assignment_submissions (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_assignments_homework_id_section_id ON assignments (homework_id, section_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_assignments_school_id ON assignments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_assignments_section_id ON assignments (section_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_attendance_logs_school_id ON attendance_logs (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_attendance_logs_student_attendance_id ON attendance_logs (student_attendance_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_audit_logs_created_at ON audit_logs (created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_audit_logs_school_id_entity_type_entity_id ON audit_logs (school_id, entity_type, entity_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_bank_reconciliations_gateway_gateway_payment_id ON bank_reconciliations (gateway, gateway_payment_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_bank_reconciliations_school_id ON bank_reconciliations (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_behavioural_remarks_school_id ON behavioural_remarks (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_book_issues_library_book_id ON book_issues (library_book_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_book_issues_school_id ON book_issues (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_book_returns_book_issue_id ON book_returns (book_issue_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_book_returns_school_id ON book_returns (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_branches_school_id ON branches (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_branches_school_id_code ON branches (school_id, code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_branches_school_id1 ON branches (school_id1);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_cashier_collections_cashier_user_id_business_date ON cashier_collections (cashier_user_id, business_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_cashier_collections_school_id ON cashier_collections (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_class_subjects_class_id ON class_subjects (class_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_class_subjects_school_id ON class_subjects (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_class_subjects_subject_id ON class_subjects (subject_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_classes_school_id ON classes (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_device_tokens_token ON device_tokens (token);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_drivers_school_id ON drivers (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_employee_attendance_employee_id_employee_type_date ON employee_attendance (employee_id, employee_type, date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_employee_attendance_school_id ON employee_attendance (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_employee_leaves_school_id ON employee_leaves (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_employee_salaries_school_id ON employee_salaries (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_events_school_id ON events (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_examination_subjects_examination_id ON examination_subjects (examination_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_examination_subjects_school_id ON examination_subjects (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_examination_subjects_subject_id ON examination_subjects (subject_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_examinations_school_id ON examinations (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_adjustments_school_id ON fee_adjustments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_audit_logs_entity_type_entity_id ON fee_audit_logs (entity_type, entity_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_audit_logs_school_id ON fee_audit_logs (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_categories_school_id ON fee_categories (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_fee_categories_school_id_code ON fee_categories (school_id, code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_concessions_school_id ON fee_concessions (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_concessions_student_id ON fee_concessions (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_demands_fee_category_id ON fee_demands (fee_category_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_demands_school_id ON fee_demands (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_demands_school_id_due_date_status ON fee_demands (school_id, due_date, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_demands_student_id_academic_session_id_status ON fee_demands (student_id, academic_session_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_fee_demands_student_id_fee_installment_id_fee_category_id ON fee_demands (student_id, fee_installment_id, fee_category_id) WHERE fee_installment_id IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_discounts_school_id ON fee_discounts (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_installments_fee_structure_id ON fee_installments (fee_structure_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_installments_school_id ON fee_installments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_payment_allocations_fee_demand_id ON fee_payment_allocations (fee_demand_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_payment_allocations_fee_payment_id ON fee_payment_allocations (fee_payment_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_payment_allocations_school_id ON fee_payment_allocations (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_payments_collected_by_user_id_paid_at ON fee_payments (collected_by_user_id, paid_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_fee_payments_payment_transaction_id ON fee_payments (payment_transaction_id) WHERE payment_transaction_id IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_payments_school_id ON fee_payments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_fee_payments_school_id_idempotency_key ON fee_payments (school_id, idempotency_key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_payments_school_id_paid_at ON fee_payments (school_id, paid_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_payments_student_id ON fee_payments (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_fee_receipts_fee_payment_id ON fee_receipts (fee_payment_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_receipts_school_id ON fee_receipts (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_fee_receipts_school_id_receipt_number ON fee_receipts (school_id, receipt_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_refunds_fee_payment_id ON fee_refunds (fee_payment_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_refunds_school_id ON fee_refunds (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_structure_items_fee_category_id ON fee_structure_items (fee_category_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_structure_items_fee_structure_id ON fee_structure_items (fee_structure_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_structure_items_school_id ON fee_structure_items (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_structures_academic_session_id ON fee_structures (academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_fee_structures_school_id ON fee_structures (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_file_attachments_school_id ON file_attachments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_grade_configurations_school_id ON grade_configurations (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_holidays_school_id ON holidays (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_homework_school_id ON homework (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_homework_subject_id ON homework (subject_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_late_fee_exemptions_school_id ON late_fee_exemptions (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_late_fee_rules_school_id ON late_fee_rules (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_learning_materials_school_id ON learning_materials (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_leave_applications_school_id ON leave_applications (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_leave_applications_student_id ON leave_applications (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_library_books_school_id ON library_books (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_library_books_school_id_isbn ON library_books (school_id, isbn);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_messages_school_id ON messages (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_messages_thread_id_created_at ON messages (thread_id, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_notification_logs_notification_id ON notification_logs (notification_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_notification_logs_school_id ON notification_logs (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_notifications_school_id ON notifications (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_notifications_user_id_read_at ON notifications (user_id, read_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_parent_student_mappings_parent_id_student_id ON parent_student_mappings (parent_id, student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_parent_student_mappings_school_id ON parent_student_mappings (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_parent_student_mappings_student_id ON parent_student_mappings (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_parent_teacher_meetings_school_id ON parent_teacher_meetings (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_parents_school_id ON parents (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_payment_gateway_configs_school_id ON payment_gateway_configs (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_payment_gateway_configs_school_id_gateway ON payment_gateway_configs (school_id, gateway);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_payment_gateway_events_gateway_event_id ON payment_gateway_events (gateway, event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_payment_transactions_gateway_gateway_order_id ON payment_transactions (gateway, gateway_order_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_payment_transactions_gateway_gateway_payment_id ON payment_transactions (gateway, gateway_payment_id) WHERE gateway_payment_id IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_payment_transactions_school_id ON payment_transactions (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_permissions_code ON permissions (code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_receipt_sequences_school_id ON receipt_sequences (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_receipt_sequences_school_id_academic_session_id ON receipt_sequences (school_id, academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_refresh_tokens_family_id ON refresh_tokens (family_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_refresh_tokens_token_hash ON refresh_tokens (token_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_refresh_tokens_user_id ON refresh_tokens (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_report_cards_examination_id ON report_cards (examination_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_report_cards_school_id ON report_cards (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_report_cards_student_id_examination_id ON report_cards (student_id, examination_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_role_permissions_permission_id ON role_permissions (permission_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_role_permissions_role_id_permission_id ON role_permissions (role_id, permission_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_roles_school_id ON roles (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_roles_school_id_normalized_name ON roles (school_id, normalized_name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_school_settings_school_id ON school_settings (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_school_settings_school_id_key ON school_settings (school_id, key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_schools_code ON schools (code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_sections_academic_session_id ON sections (academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_sections_class_id_academic_session_id_name ON sections (class_id, academic_session_id, name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_sections_school_id ON sections (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_staff_school_id ON staff (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_staff_school_id_employee_code ON staff (school_id, employee_code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_attendance_school_id ON student_attendance (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_attendance_section_id_date ON student_attendance (section_id, date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_student_attendance_student_id_date ON student_attendance (student_id, date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_documents_school_id ON student_documents (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_documents_student_id ON student_documents (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_enrollments_academic_session_id ON student_enrollments (academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_enrollments_school_id ON student_enrollments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_student_enrollments_section_id_roll_number ON student_enrollments (section_id, roll_number) WHERE roll_number IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_student_enrollments_student_id_academic_session_id ON student_enrollments (student_id, academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_fee_assignments_fee_structure_id ON student_fee_assignments (fee_structure_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_fee_assignments_school_id ON student_fee_assignments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_fee_assignments_student_id ON student_fee_assignments (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_fee_ledgers_reference_type_reference_id ON student_fee_ledgers (reference_type, reference_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_fee_ledgers_school_id ON student_fee_ledgers (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_fee_ledgers_student_id_academic_session_id_entry_da ON student_fee_ledgers (student_id, academic_session_id, entry_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_student_marks_examination_subject_id_student_id ON student_marks (examination_subject_id, student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_marks_school_id ON student_marks (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_marks_student_id ON student_marks (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_transport_mappings_school_id ON student_transport_mappings (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_student_transport_mappings_student_id_academic_session_id_f ON student_transport_mappings (student_id, academic_session_id, from_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_student_transport_mappings_transport_stop_id ON student_transport_mappings (transport_stop_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_students_school_id ON students (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_students_school_id_admission_number ON students (school_id, admission_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_students_school_id_first_name_last_name ON students (school_id, first_name, last_name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_subjects_school_id ON subjects (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_subjects_school_id_code ON subjects (school_id, code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_substitute_assignments_school_id ON substitute_assignments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_substitute_assignments_timetable_period_id ON substitute_assignments (timetable_period_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_system_settings_key ON system_settings (key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_teacher_assignments_school_id ON teacher_assignments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_teacher_assignments_section_id ON teacher_assignments (section_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_teacher_assignments_subject_id ON teacher_assignments (subject_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_teacher_assignments_teacher_id_section_id_subject_id_academ ON teacher_assignments (teacher_id, section_id, subject_id, academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_teachers_school_id ON teachers (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_teachers_school_id_employee_code ON teachers (school_id, employee_code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_timetable_periods_school_id ON timetable_periods (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_timetable_periods_teacher_id_day_start_time ON timetable_periods (teacher_id, day, start_time);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_timetable_periods_timetable_id_day_period_number ON timetable_periods (timetable_id, day, period_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_timetables_school_id ON timetables (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_timetables_section_id ON timetables (section_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_transport_routes_driver_id ON transport_routes (driver_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_transport_routes_school_id ON transport_routes (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_transport_routes_vehicle_id ON transport_routes (vehicle_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_transport_stops_school_id ON transport_stops (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_transport_stops_transport_route_id ON transport_stops (transport_route_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_user_roles_role_id ON user_roles (role_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_user_roles_school_id ON user_roles (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_user_roles_user_id_role_id_branch_id ON user_roles (user_id, role_id, branch_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_users_school_id_mobile ON users (school_id, mobile) WHERE mobile IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_users_school_id_normalized_email ON users (school_id, normalized_email) WHERE normalized_email IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE INDEX ix_vehicles_school_id ON vehicles (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    CREATE UNIQUE INDEX ix_vehicles_school_id_registration_number ON vehicles (school_id, registration_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207070049_InitialSchema') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261207070049_InitialSchema', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207073217_Phase2_Identity') THEN
    ALTER TABLE users ADD is_platform_admin boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207073217_Phase2_Identity') THEN
    ALTER TABLE users ADD must_set_password boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207073217_Phase2_Identity') THEN
    ALTER TABLE roles ADD system_role integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207073217_Phase2_Identity') THEN
    ALTER TABLE otp_codes ADD school_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207073217_Phase2_Identity') THEN
    ALTER TABLE otp_codes ADD user_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207073217_Phase2_Identity') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261207073217_Phase2_Identity', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207074814_Phase3_Configuration') THEN
    DROP INDEX ix_class_subjects_class_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207074814_Phase3_Configuration') THEN
    CREATE INDEX ix_holidays_academic_session_id_from_date ON holidays (academic_session_id, from_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207074814_Phase3_Configuration') THEN
    CREATE INDEX ix_events_school_id_starts_at ON events (school_id, starts_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207074814_Phase3_Configuration') THEN
    CREATE UNIQUE INDEX ix_class_subjects_class_id_subject_id_academic_session_id ON class_subjects (class_id, subject_id, academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207074814_Phase3_Configuration') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261207074814_Phase3_Configuration', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    ALTER TABLE students ADD pen_number character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    ALTER TABLE students ADD transfer_certificate_number character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    ALTER TABLE students ADD transferred_to_school character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    CREATE TABLE employee_documents (
        id uuid NOT NULL,
        employee_id uuid NOT NULL,
        employee_type integer NOT NULL,
        document_type character varying(500) NOT NULL,
        file_attachment_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_employee_documents PRIMARY KEY (id),
        CONSTRAINT fk_employee_documents_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    CREATE TABLE number_sequences (
        id uuid NOT NULL,
        key character varying(500) NOT NULL,
        next_value bigint NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_number_sequences PRIMARY KEY (id),
        CONSTRAINT fk_number_sequences_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    CREATE UNIQUE INDEX ix_parents_school_id_mobile ON parents (school_id, mobile) WHERE is_deleted = false;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    CREATE INDEX ix_employee_documents_employee_id_employee_type ON employee_documents (employee_id, employee_type);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    CREATE INDEX ix_employee_documents_school_id ON employee_documents (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    CREATE INDEX ix_number_sequences_school_id ON number_sequences (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    CREATE UNIQUE INDEX ix_number_sequences_school_id_key ON number_sequences (school_id, key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207082959_Phase4_People') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261207082959_Phase4_People', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    DROP INDEX ix_student_attendance_student_id_date;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    DROP INDEX ix_leave_applications_student_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves DROP COLUMN leave_type;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE student_attendance RENAME COLUMN marked_by_teacher_id TO marked_by_user_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves RENAME COLUMN approved_by TO reviewed_by;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE student_attendance ADD period_number integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE student_attendance ADD subject_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE leave_applications ADD reviewed_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves ADD academic_session_id uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves ADD applied_by_user_id uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves ADD days numeric(5,1) NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves ADD is_half_day boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves ADD leave_type_id uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves ADD review_comment character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves ADD reviewed_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_attendance ADD marked_by_user_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE TABLE attendance_registers (
        id uuid NOT NULL,
        section_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        date date NOT NULL,
        period_number integer NOT NULL,
        subject_id uuid,
        marked_by_user_id uuid NOT NULL,
        marked_at timestamp with time zone NOT NULL,
        reopened_until timestamp with time zone,
        reopened_by uuid,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_attendance_registers PRIMARY KEY (id),
        CONSTRAINT fk_attendance_registers_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_attendance_registers_sections_section_id FOREIGN KEY (section_id) REFERENCES sections (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE TABLE leave_balance_adjustments (
        id uuid NOT NULL,
        employee_id uuid NOT NULL,
        employee_type integer NOT NULL,
        leave_type_id uuid NOT NULL,
        academic_session_id uuid NOT NULL,
        days numeric(5,1) NOT NULL,
        reason character varying(300) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_leave_balance_adjustments PRIMARY KEY (id),
        CONSTRAINT fk_leave_balance_adjustments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE TABLE leave_types (
        id uuid NOT NULL,
        code character varying(10) NOT NULL,
        name character varying(80) NOT NULL,
        annual_quota numeric(5,1),
        is_paid boolean NOT NULL,
        allow_half_day boolean NOT NULL,
        applies_to integer,
        is_active boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        is_deleted boolean NOT NULL,
        deleted_at timestamp with time zone,
        deleted_by uuid,
        CONSTRAINT pk_leave_types PRIMARY KEY (id),
        CONSTRAINT fk_leave_types_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_student_attendance_academic_session_id_student_id_period_nu ON student_attendance (academic_session_id, student_id, period_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE UNIQUE INDEX ix_student_attendance_student_id_date_period_number ON student_attendance (student_id, date, period_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_leave_applications_student_id_from_date ON leave_applications (student_id, from_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_employee_leaves_employee_id_employee_type_from_date ON employee_leaves (employee_id, employee_type, from_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_employee_leaves_leave_type_id ON employee_leaves (leave_type_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_employee_leaves_status_from_date ON employee_leaves (status, from_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_attendance_registers_date ON attendance_registers (date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_attendance_registers_school_id ON attendance_registers (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE UNIQUE INDEX ix_attendance_registers_section_id_date_period_number ON attendance_registers (section_id, date, period_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_leave_balance_adjustments_employee_id_employee_type_academi ON leave_balance_adjustments (employee_id, employee_type, academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_leave_balance_adjustments_school_id ON leave_balance_adjustments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE INDEX ix_leave_types_school_id ON leave_types (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    CREATE UNIQUE INDEX ix_leave_types_school_id_code ON leave_types (school_id, code) WHERE is_deleted = false;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    ALTER TABLE employee_leaves ADD CONSTRAINT fk_employee_leaves_leave_types_leave_type_id FOREIGN KEY (leave_type_id) REFERENCES leave_types (id) ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN

    INSERT INTO leave_types (id, school_id, code, name, annual_quota, is_paid, allow_half_day, applies_to, is_active, is_deleted, created_at)
    SELECT gen_random_uuid(), s.id, v.code, v.name, v.quota, v.paid, v.half, NULL, true, false, now()
    FROM schools s
    CROSS JOIN (VALUES ('CL', 'Casual Leave', 12.0::numeric, true, true), ('SL', 'Sick Leave', 10.0, true, true),
                       ('EL', 'Earned Leave', 15.0, true, false), ('LWP', 'Leave Without Pay', NULL, false, true)) AS v(code, name, quota, paid, half)
    WHERE NOT EXISTS (SELECT 1 FROM leave_types t WHERE t.school_id = s.id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261207095915_Phase6_Attendance') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261207095915_Phase6_Attendance', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE learning_materials ALTER COLUMN title TYPE character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE learning_materials ALTER COLUMN material_type TYPE character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE learning_materials ALTER COLUMN description TYPE character varying(2000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE learning_materials ADD link_url character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE homework ALTER COLUMN title TYPE character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE homework ALTER COLUMN max_score TYPE numeric(6,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE homework ADD allow_late_submission boolean NOT NULL DEFAULT TRUE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE assignment_submissions ADD attempts integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE assignment_submissions ADD is_late boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE assignment_submissions ADD submitted_by_user_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    ALTER TABLE assignment_evaluations ALTER COLUMN score TYPE numeric(6,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    CREATE INDEX ix_learning_materials_class_id_subject_id_academic_session_id ON learning_materials (class_id, subject_id, academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    CREATE INDEX ix_homework_academic_session_id_due_at ON homework (academic_session_id, due_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    CREATE INDEX ix_homework_teacher_id_due_at ON homework (teacher_id, due_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208063654_Phase7_Homework') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261208063654_Phase7_Homework', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    DROP INDEX ix_report_cards_examination_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    DROP INDEX ix_examination_subjects_examination_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE student_marks RENAME COLUMN entered_by_teacher_id TO entered_by_user_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE student_marks ALTER COLUMN theory_marks TYPE numeric(6,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE student_marks ALTER COLUMN remarks TYPE character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE student_marks ALTER COLUMN practical_marks TYPE numeric(6,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE student_marks ADD is_exempt boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ALTER COLUMN total_obtained TYPE numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ALTER COLUMN total_max TYPE numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ALTER COLUMN percentage TYPE numeric(5,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ADD failed_subjects integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ADD passed boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ADD present_days integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ADD section_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ADD section_rank integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE report_cards ADD working_days integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examinations ALTER COLUMN weightage_percent TYPE numeric(5,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examinations ALTER COLUMN name TYPE character varying(120);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examinations ALTER COLUMN exam_type TYPE character varying(40);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examinations ADD principal_remarks character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examinations ADD published_by uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examinations ADD show_rank boolean NOT NULL DEFAULT TRUE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examination_subjects ALTER COLUMN passing_marks TYPE numeric(6,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examination_subjects ALTER COLUMN max_theory_marks TYPE numeric(6,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    ALTER TABLE examination_subjects ALTER COLUMN max_practical_marks TYPE numeric(6,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    CREATE TABLE marks_sheets (
        id uuid NOT NULL,
        examination_subject_id uuid NOT NULL,
        section_id uuid NOT NULL,
        status integer NOT NULL,
        submitted_by uuid,
        submitted_at timestamp with time zone,
        approved_by uuid,
        approved_at timestamp with time zone,
        return_reason character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_marks_sheets PRIMARY KEY (id),
        CONSTRAINT fk_marks_sheets_examination_subjects_examination_subject_id FOREIGN KEY (examination_subject_id) REFERENCES examination_subjects (id) ON DELETE RESTRICT,
        CONSTRAINT fk_marks_sheets_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT,
        CONSTRAINT fk_marks_sheets_sections_section_id FOREIGN KEY (section_id) REFERENCES sections (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    CREATE INDEX ix_report_cards_examination_id_section_id ON report_cards (examination_id, section_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    CREATE INDEX ix_examinations_academic_session_id_start_date ON examinations (academic_session_id, start_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    CREATE UNIQUE INDEX ix_examination_subjects_examination_id_class_id_subject_id ON examination_subjects (examination_id, class_id, subject_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    CREATE UNIQUE INDEX ix_marks_sheets_examination_subject_id_section_id ON marks_sheets (examination_subject_id, section_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    CREATE INDEX ix_marks_sheets_school_id ON marks_sheets (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    CREATE INDEX ix_marks_sheets_section_id ON marks_sheets (section_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208071010_Phase8_Exams') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261208071010_Phase8_Exams', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    DROP INDEX ix_student_fee_assignments_student_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    DROP INDEX ix_fee_structures_academic_session_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    DROP INDEX ix_fee_structure_items_fee_structure_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    DROP INDEX ix_fee_installments_fee_structure_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    DROP INDEX ix_fee_concessions_student_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE late_fee_exemptions ALTER COLUMN reason TYPE character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_structures ALTER COLUMN name TYPE character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_refunds ADD cancel_demands boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_refunds ADD completed_by uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_refunds ADD refund_mode integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_refunds ADD refund_payment_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_refunds ADD refund_reference character varying(50);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_refunds ADD rejection_reason character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_payments ALTER COLUMN instrument_number TYPE character varying(50);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_payments ALTER COLUMN idempotency_key TYPE character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_payments ALTER COLUMN bank_name TYPE character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_payments ADD remarks character varying(400);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_installments ALTER COLUMN share_percent TYPE numeric(7,4);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_installments ALTER COLUMN name TYPE character varying(60);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_demands ADD carried_forward_to_demand_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_demands ADD description character varying(200) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_concessions ALTER COLUMN reason TYPE character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_adjustments ALTER COLUMN reason TYPE character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ALTER COLUMN payment_reference TYPE character varying(320);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD breakdown_json jsonb NOT NULL DEFAULT '{}';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD days_in_month integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD designation character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD employee_code character varying(30);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD employee_name character varying(150);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD gross_earnings numeric(18,2) NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD is_reversed boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD lop_amount numeric(18,2) NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD lop_days numeric(18,2) NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD payable_days numeric(18,2) NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD payroll_run_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE employee_salaries ADD reversal_of_salary_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE TABLE employee_salary_structures (
        id uuid NOT NULL,
        employee_id uuid NOT NULL,
        employee_type integer NOT NULL,
        effective_from date NOT NULL,
        basic numeric(18,2) NOT NULL,
        components_json jsonb NOT NULL,
        remarks character varying(300),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_employee_salary_structures PRIMARY KEY (id),
        CONSTRAINT ck_salary_structures_basic_positive CHECK (basic > 0),
        CONSTRAINT fk_employee_salary_structures_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE TABLE payroll_adjustments (
        id uuid NOT NULL,
        employee_id uuid NOT NULL,
        employee_type integer NOT NULL,
        year integer NOT NULL,
        month integer NOT NULL,
        label character varying(60) NOT NULL,
        amount numeric(18,2) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_payroll_adjustments PRIMARY KEY (id),
        CONSTRAINT fk_payroll_adjustments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE TABLE payroll_runs (
        id uuid NOT NULL,
        year integer NOT NULL,
        month integer NOT NULL,
        status integer NOT NULL,
        finalized_by uuid NOT NULL,
        finalized_at timestamp with time zone NOT NULL,
        notes character varying(300),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_payroll_runs PRIMARY KEY (id),
        CONSTRAINT fk_payroll_runs_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE TABLE student_fee_settlements (
        id uuid NOT NULL,
        student_id uuid NOT NULL,
        leaving_date date NOT NULL,
        dues_outstanding numeric(18,2) NOT NULL,
        cancelled_amount numeric(18,2) NOT NULL,
        refund_requested numeric(18,2) NOT NULL,
        notes character varying(500),
        settled_by uuid NOT NULL,
        settled_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_student_fee_settlements PRIMARY KEY (id),
        CONSTRAINT fk_student_fee_settlements_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE UNIQUE INDEX ix_student_fee_assignments_student_id_academic_session_id ON student_fee_assignments (student_id, academic_session_id) WHERE is_active;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE UNIQUE INDEX ix_student_fee_assignments_student_id_academic_session_id_fee_ ON student_fee_assignments (student_id, academic_session_id, fee_structure_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_late_fee_exemptions_student_id_fee_demand_id ON late_fee_exemptions (student_id, fee_demand_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_fee_structures_academic_session_id_class_id_section_id ON fee_structures (academic_session_id, class_id, section_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE UNIQUE INDEX ix_fee_structure_items_fee_structure_id_fee_category_id ON fee_structure_items (fee_structure_id, fee_category_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    ALTER TABLE fee_structure_items ADD CONSTRAINT ck_fee_structure_items_amount_positive CHECK (amount > 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_fee_refunds_student_id_status ON fee_refunds (student_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_fee_payments_cashier_collection_id ON fee_payments (cashier_collection_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_fee_installments_fee_structure_id_sequence ON fee_installments (fee_structure_id, sequence);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_fee_concessions_student_id_academic_session_id ON fee_concessions (student_id, academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_fee_adjustments_student_id ON fee_adjustments (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_employee_salaries_employee_id_employee_type_year_month ON employee_salaries (employee_id, employee_type, year, month);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_employee_salaries_payroll_run_id ON employee_salaries (payroll_run_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_employee_salary_structures_school_id ON employee_salary_structures (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE UNIQUE INDEX ix_employee_salary_structures_school_id_employee_id_employee_t ON employee_salary_structures (school_id, employee_id, employee_type, effective_from);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_payroll_adjustments_school_id ON payroll_adjustments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_payroll_adjustments_school_id_year_month ON payroll_adjustments (school_id, year, month);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_payroll_runs_school_id ON payroll_runs (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE UNIQUE INDEX ix_payroll_runs_school_id_year_month ON payroll_runs (school_id, year, month);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_student_fee_settlements_school_id ON student_fee_settlements (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    CREATE INDEX ix_student_fee_settlements_student_id ON student_fee_settlements (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    INSERT INTO role_permissions (id, role_id, permission_id, created_at)
    SELECT gen_random_uuid(), r.id, p.id, now()
    FROM roles r JOIN permissions p ON p.code = 'fees.read'
    WHERE r.system_role = 8 AND r.is_system
      AND NOT EXISTS (SELECT 1 FROM role_permissions x WHERE x.role_id = r.id AND x.permission_id = p.id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208080829_Phase9_Fees') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261208080829_Phase9_Fees', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    DROP INDEX ix_payment_gateway_events_gateway_event_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    DROP INDEX ix_bank_reconciliations_gateway_gateway_payment_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ALTER COLUMN gateway_payment_id TYPE character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ALTER COLUMN gateway_order_id TYPE character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ALTER COLUMN failure_reason TYPE character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD captured_amount numeric(18,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD checkout_token_expires_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD checkout_token_hash character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD fee_payment_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD gateway_session_id character varying(400);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD is_test_mode boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD last_checked_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD merchant_order_ref character varying(45) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD needs_review boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD receipt_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD review_note character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD reviewed_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD reviewed_by uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_transactions ADD settled_via character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_gateway_events ALTER COLUMN payload_json TYPE text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_gateway_events ALTER COLUMN event_type TYPE character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_gateway_events ALTER COLUMN event_id TYPE character varying(120);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_gateway_configs ALTER COLUMN key_id TYPE character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_gateway_configs ADD last_test_result character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_gateway_configs ADD last_tested_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE payment_gateway_configs ADD secret_hint character varying(8);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE bank_reconciliations ALTER COLUMN settlement_id TYPE character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE bank_reconciliations ALTER COLUMN notes TYPE character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE bank_reconciliations ALTER COLUMN gateway_payment_id TYPE character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE bank_reconciliations ADD entry_type character varying(10) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE bank_reconciliations ADD gateway_tax numeric(18,2) NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE bank_reconciliations ADD import_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE bank_reconciliations ADD resolved_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    ALTER TABLE bank_reconciliations ADD resolved_by uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE TABLE reconciliation_imports (
        id uuid NOT NULL,
        gateway integer NOT NULL,
        file_name character varying(200) NOT NULL,
        rows integer NOT NULL,
        matched integer NOT NULL,
        mismatched integer NOT NULL,
        unmatched integer NOT NULL,
        skipped integer NOT NULL,
        imported_by uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_reconciliation_imports PRIMARY KEY (id),
        CONSTRAINT fk_reconciliation_imports_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE UNIQUE INDEX ix_payment_transactions_checkout_token_hash ON payment_transactions (checkout_token_hash) WHERE checkout_token_hash IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE UNIQUE INDEX ix_payment_transactions_school_id_merchant_order_ref ON payment_transactions (school_id, merchant_order_ref);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE INDEX ix_payment_transactions_school_id_status_created_at ON payment_transactions (school_id, status, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE INDEX ix_payment_transactions_student_id ON payment_transactions (student_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE UNIQUE INDEX ix_payment_gateway_events_school_id_gateway_event_id ON payment_gateway_events (school_id, gateway, event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE UNIQUE INDEX ix_bank_reconciliations_school_id_gateway_gateway_payment_id_e ON bank_reconciliations (school_id, gateway, gateway_payment_id, entry_type);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE INDEX ix_bank_reconciliations_school_id_status ON bank_reconciliations (school_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    CREATE INDEX ix_reconciliation_imports_school_id ON reconciliation_imports (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261208095954_Phase10_OnlinePayments') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261208095954_Phase10_OnlinePayments', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    DROP INDEX ix_timetables_section_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    DROP INDEX ix_timetable_periods_teacher_id_day_start_time;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    DROP INDEX ix_substitute_assignments_timetable_period_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE timetables ADD is_published boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE timetables ADD notes character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE timetables ADD published_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE timetables ADD published_by_user_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE timetable_periods ALTER COLUMN room TYPE character varying(40);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE substitute_assignments ALTER COLUMN reason TYPE character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE substitute_assignments ADD period_number integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE substitute_assignments ADD section_id uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    ALTER TABLE substitute_assignments ADD subject_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    CREATE UNIQUE INDEX ix_timetables_one_draft_per_section ON timetables (section_id) WHERE is_published = false;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    CREATE INDEX ix_timetables_section_id_is_published_effective_from ON timetables (section_id, is_published, effective_from);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    CREATE INDEX ix_timetable_periods_teacher_id_day_period_number ON timetable_periods (teacher_id, day, period_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    CREATE UNIQUE INDEX ix_substitute_assignments_school_id_date_period_number_substit ON substitute_assignments (school_id, date, period_number, substitute_teacher_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    CREATE INDEX ix_substitute_assignments_school_id_section_id_date ON substitute_assignments (school_id, section_id, date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    CREATE UNIQUE INDEX ix_substitute_assignments_timetable_period_id_date ON substitute_assignments (timetable_period_id, date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209065006_Phase11_Timetable') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261209065006_Phase11_Timetable', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE parent_teacher_meetings ALTER COLUMN status TYPE character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE parent_teacher_meetings ALTER COLUMN notes TYPE character varying(2000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE parent_teacher_meetings ADD awaiting_user_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE parent_teacher_meetings ADD mode character varying(20) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE parent_teacher_meetings ADD requested_by_user_id uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE parent_teacher_meetings ADD response character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE notification_logs ALTER COLUMN provider_message_id TYPE character varying(1000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE notification_logs ALTER COLUMN destination TYPE character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE notification_logs ADD delivered_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE notification_logs ADD next_attempt_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE notification_logs ADD receipt_check_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE notification_logs ADD sent_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE messages ADD attachment_file_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ALTER COLUMN title TYPE character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD audience_groups character varying(60) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD extra_channels character varying(60);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD is_urgent boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD published_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD recipient_count integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD requires_acknowledgement boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD status integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD withdraw_reason character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE announcements ADD withdrawn_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE TABLE announcement_recipients (
        id uuid NOT NULL,
        announcement_id uuid NOT NULL,
        user_id uuid NOT NULL,
        role character varying(10) NOT NULL,
        student_id uuid,
        section_id uuid,
        read_at timestamp with time zone,
        acknowledged_at timestamp with time zone,
        reminded_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_announcement_recipients PRIMARY KEY (id),
        CONSTRAINT fk_announcement_recipients_announcements_announcement_id FOREIGN KEY (announcement_id) REFERENCES announcements (id) ON DELETE RESTRICT,
        CONSTRAINT fk_announcement_recipients_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE TABLE message_threads (
        id uuid NOT NULL,
        subject character varying(150) NOT NULL,
        category character varying(20) NOT NULL,
        student_id uuid,
        parent_user_id uuid NOT NULL,
        staff_user_id uuid NOT NULL,
        started_by_user_id uuid NOT NULL,
        is_resolved boolean NOT NULL,
        resolved_by_user_id uuid,
        resolved_at timestamp with time zone,
        last_message_at timestamp with time zone NOT NULL,
        last_message_preview character varying(160) NOT NULL,
        parent_unread integer NOT NULL,
        staff_unread integer NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_message_threads PRIMARY KEY (id),
        CONSTRAINT fk_message_threads_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE TABLE messaging_channel_configs (
        id uuid NOT NULL,
        channel integer NOT NULL,
        provider character varying(30) NOT NULL,
        is_enabled boolean NOT NULL,
        sender_id character varying(200),
        username character varying(200),
        encrypted_secret character varying(500) NOT NULL,
        secret_hint character varying(10),
        settings_json jsonb NOT NULL,
        last_tested_at timestamp with time zone,
        last_test_result character varying(300),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_messaging_channel_configs PRIMARY KEY (id),
        CONSTRAINT fk_messaging_channel_configs_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_parent_teacher_meetings_parent_id_scheduled_at ON parent_teacher_meetings (parent_id, scheduled_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_parent_teacher_meetings_teacher_id_scheduled_at ON parent_teacher_meetings (teacher_id, scheduled_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_notifications_user_id_created_at ON notifications (user_id, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_notification_logs_school_id_channel_created_at ON notification_logs (school_id, channel, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_notification_logs_status_next_attempt_at ON notification_logs (status, next_attempt_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_notification_logs_status_receipt_check_at ON notification_logs (status, receipt_check_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_announcements_school_id_status_publish_at ON announcements (school_id, status, publish_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE UNIQUE INDEX ix_announcement_recipients_announcement_id_user_id ON announcement_recipients (announcement_id, user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_announcement_recipients_school_id ON announcement_recipients (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_announcement_recipients_user_id_read_at ON announcement_recipients (user_id, read_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_message_threads_parent_user_id_last_message_at ON message_threads (parent_user_id, last_message_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_message_threads_school_id ON message_threads (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_message_threads_staff_user_id_last_message_at ON message_threads (staff_user_id, last_message_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE INDEX ix_messaging_channel_configs_school_id ON messaging_channel_configs (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    CREATE UNIQUE INDEX ix_messaging_channel_configs_school_id_channel ON messaging_channel_configs (school_id, channel);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    ALTER TABLE messages ADD CONSTRAINT fk_messages_message_threads_thread_id FOREIGN KEY (thread_id) REFERENCES message_threads (id) ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209080156_Phase12_Communication') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261209080156_Phase12_Communication', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    DROP INDEX ix_transport_stops_transport_route_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    DROP INDEX ix_student_transport_mappings_transport_stop_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    DROP INDEX ix_book_returns_book_issue_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ALTER COLUMN registration_number TYPE character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ALTER COLUMN gps_device_id TYPE character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ADD gps_key_hash character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ADD last_latitude numeric(10,7);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ADD last_longitude numeric(10,7);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ADD last_seen_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ADD last_speed_kmph numeric(18,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ADD permit_valid_till date;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ADD puc_valid_till date;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE vehicles ADD vehicle_type character varying(20) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE transport_stops ALTER COLUMN name TYPE character varying(120);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE transport_stops ALTER COLUMN longitude TYPE numeric(10,7);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE transport_stops ALTER COLUMN latitude TYPE numeric(10,7);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE transport_stops ADD is_active boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE transport_stops ADD landmark character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE transport_routes ADD code character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE transport_routes ADD is_active boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE student_transport_mappings ADD notes character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE library_books ALTER COLUMN title TYPE character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE library_books ALTER COLUMN isbn TYPE character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE library_books ALTER COLUMN category TYPE character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE library_books ALTER COLUMN author TYPE character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE library_books ADD language character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE library_books ADD price numeric(18,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE library_books ADD published_year integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE library_books ADD reference_only boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE drivers ADD is_active boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE drivers ADD police_verified boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_returns ALTER COLUMN condition TYPE character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_returns ADD days_late integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_returns ADD fee_demand_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_returns ADD fine_note character varying(300);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_returns ADD fine_waived boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_returns ADD lost boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_issues ALTER COLUMN borrower_user_id DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_issues ADD employee_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_issues ADD employee_type integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_issues ADD library_book_copy_id uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_issues ADD renewals integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE TABLE library_book_copies (
        id uuid NOT NULL,
        library_book_id uuid NOT NULL,
        accession_number character varying(30) NOT NULL,
        status integer NOT NULL,
        acquired_on date,
        notes character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_library_book_copies PRIMARY KEY (id),
        CONSTRAINT fk_library_book_copies_library_books_library_book_id FOREIGN KEY (library_book_id) REFERENCES library_books (id) ON DELETE RESTRICT,
        CONSTRAINT fk_library_book_copies_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE TABLE library_reservations (
        id uuid NOT NULL,
        library_book_id uuid NOT NULL,
        student_id uuid,
        employee_id uuid,
        employee_type integer,
        borrower_user_id uuid,
        status integer NOT NULL,
        held_copy_id uuid,
        ready_until date,
        closed_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_library_reservations PRIMARY KEY (id),
        CONSTRAINT fk_library_reservations_library_books_library_book_id FOREIGN KEY (library_book_id) REFERENCES library_books (id) ON DELETE RESTRICT,
        CONSTRAINT fk_library_reservations_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE TABLE vehicle_locations (
        id uuid NOT NULL,
        vehicle_id uuid NOT NULL,
        recorded_at timestamp with time zone NOT NULL,
        latitude numeric(10,7) NOT NULL,
        longitude numeric(10,7) NOT NULL,
        speed_kmph numeric(18,2),
        heading numeric(18,2),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_vehicle_locations PRIMARY KEY (id),
        CONSTRAINT fk_vehicle_locations_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE UNIQUE INDEX ix_vehicles_gps_device_id ON vehicles (gps_device_id) WHERE gps_device_id IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_transport_stops_transport_route_id_sequence ON transport_stops (transport_route_id, sequence);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_student_transport_mappings_transport_stop_id_to_date ON student_transport_mappings (transport_stop_id, to_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_library_books_school_id_title ON library_books (school_id, title);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE UNIQUE INDEX ix_book_returns_book_issue_id ON book_returns (book_issue_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_book_issues_employee_id_status ON book_issues (employee_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE UNIQUE INDEX ix_book_issues_library_book_copy_id ON book_issues (library_book_copy_id) WHERE status IN (1, 4);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_book_issues_school_id_status_due_on ON book_issues (school_id, status, due_on);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_book_issues_student_id_status ON book_issues (student_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_library_book_copies_library_book_id ON library_book_copies (library_book_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_library_book_copies_school_id ON library_book_copies (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE UNIQUE INDEX ix_library_book_copies_school_id_accession_number ON library_book_copies (school_id, accession_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_library_reservations_library_book_id_status_created_at ON library_reservations (library_book_id, status, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_library_reservations_school_id ON library_reservations (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_vehicle_locations_school_id ON vehicle_locations (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    CREATE INDEX ix_vehicle_locations_vehicle_id_recorded_at ON vehicle_locations (vehicle_id, recorded_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    ALTER TABLE book_issues ADD CONSTRAINT fk_book_issues_library_book_copies_library_book_copy_id FOREIGN KEY (library_book_copy_id) REFERENCES library_book_copies (id) ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261209090741_Phase13_LibraryTransport') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261209090741_Phase13_LibraryTransport', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_enquiries ALTER COLUMN status TYPE character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_enquiries ALTER COLUMN source TYPE character varying(30);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_enquiries ADD application_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_enquiries ADD class_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_enquiries ADD closed_reason character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_enquiries ADD last_contacted_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_enquiries ADD next_follow_up_on date;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_enquiries ADD notes character varying(8000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_documents ALTER COLUMN document_type TYPE character varying(40);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_documents ADD is_rejected boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_documents ADD is_verified boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_documents ADD review_note character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_documents ADD reviewed_by uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ALTER COLUMN tracking_token TYPE character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD applicant_email character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD applicant_mobile character varying(15) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD date_of_birth date NOT NULL DEFAULT DATE '-infinity';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD decided_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD enrolled_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD fee_due numeric(18,2) NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD fee_waived boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD gender integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD interview_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD interview_note character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD sibling_student_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD source character varying(20) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD student_name character varying(150) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD submitted_at timestamp with time zone NOT NULL DEFAULT TIMESTAMPTZ '-infinity';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD tracking_failures integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE TABLE admission_activities (
        id uuid NOT NULL,
        admission_application_id uuid NOT NULL,
        kind character varying(20) NOT NULL,
        text character varying(2000) NOT NULL,
        visible boolean NOT NULL,
        user_id uuid,
        at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_admission_activities PRIMARY KEY (id),
        CONSTRAINT fk_admission_activities_admission_applications_admission_appli FOREIGN KEY (admission_application_id) REFERENCES admission_applications (id) ON DELETE RESTRICT,
        CONSTRAINT fk_admission_activities_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE TABLE admission_fee_payments (
        id uuid NOT NULL,
        admission_application_id uuid NOT NULL,
        method integer NOT NULL,
        gateway integer NOT NULL,
        amount numeric(18,2) NOT NULL,
        status integer NOT NULL,
        merchant_order_ref character varying(500) NOT NULL,
        gateway_order_id character varying(500),
        gateway_session_id character varying(500),
        gateway_payment_id character varying(500),
        is_test_mode boolean NOT NULL,
        checkout_token_hash character varying(500),
        checkout_token_expires_at timestamp with time zone,
        paid_at timestamp with time zone,
        failure_reason character varying(500),
        receipt_number character varying(500),
        counter_mode character varying(500),
        reference character varying(500),
        recorded_by uuid,
        settled_via character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_admission_fee_payments PRIMARY KEY (id),
        CONSTRAINT fk_admission_fee_payments_admission_applications_admission_app FOREIGN KEY (admission_application_id) REFERENCES admission_applications (id) ON DELETE RESTRICT,
        CONSTRAINT fk_admission_fee_payments_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_enquiries_school_id_status_next_follow_up_on ON admission_enquiries (school_id, status, next_follow_up_on);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_applications_academic_session_id ON admission_applications (academic_session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_applications_class_id ON admission_applications (class_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_applications_school_id_academic_session_id_class_ ON admission_applications (school_id, academic_session_id, class_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_applications_school_id_applicant_mobile ON admission_applications (school_id, applicant_mobile);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_activities_admission_application_id_at ON admission_activities (admission_application_id, at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_activities_school_id ON admission_activities (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_fee_payments_admission_application_id ON admission_fee_payments (admission_application_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE UNIQUE INDEX ix_admission_fee_payments_checkout_token_hash ON admission_fee_payments (checkout_token_hash) WHERE checkout_token_hash IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_fee_payments_gateway_gateway_order_id ON admission_fee_payments (gateway, gateway_order_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE INDEX ix_admission_fee_payments_school_id ON admission_fee_payments (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    CREATE UNIQUE INDEX ix_admission_fee_payments_school_id_merchant_order_ref ON admission_fee_payments (school_id, merchant_order_ref);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD CONSTRAINT fk_admission_applications_academic_sessions_academic_session_id FOREIGN KEY (academic_session_id) REFERENCES academic_sessions (id) ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    ALTER TABLE admission_applications ADD CONSTRAINT fk_admission_applications_classes_class_id FOREIGN KEY (class_id) REFERENCES classes (id) ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211110335_Phase14_OnlineAdmission') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261211110335_Phase14_OnlineAdmission', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211115510_Phase15_Reports') THEN
    CREATE TABLE saved_reports (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        report_key character varying(60) NOT NULL,
        name character varying(80) NOT NULL,
        filters_json jsonb NOT NULL,
        is_shared boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone,
        created_by uuid,
        updated_by uuid,
        school_id uuid NOT NULL,
        CONSTRAINT pk_saved_reports PRIMARY KEY (id),
        CONSTRAINT fk_saved_reports_schools_school_id FOREIGN KEY (school_id) REFERENCES schools (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211115510_Phase15_Reports') THEN
    CREATE INDEX ix_saved_reports_school_id ON saved_reports (school_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211115510_Phase15_Reports') THEN
    CREATE INDEX ix_saved_reports_school_id_user_id ON saved_reports (school_id, user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211115510_Phase15_Reports') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261211115510_Phase15_Reports', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212045316_Phase16_RowLevelSecurity') THEN
    CREATE OR REPLACE FUNCTION erp_apply_rls() RETURNS integer LANGUAGE plpgsql AS $fn$
    DECLARE
        r record;
        n integer := 0;
        expr text;
    BEGIN
        FOR r IN
            SELECT c.table_name, c.is_nullable
            FROM information_schema.columns c
            JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
            WHERE c.table_schema = 'public' AND c.column_name = 'school_id'
        LOOP
            expr := 'current_setting(''app.bypass_rls'', true) = ''on'' OR school_id = NULLIF(current_setting(''app.school_id'', true), '''')::uuid';
            IF r.is_nullable = 'YES' THEN
                expr := expr || ' OR school_id IS NULL';   -- platform-level rows (super admin, platform audit)
            END IF;
            EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r.table_name);
            EXECUTE format('ALTER TABLE %I FORCE ROW LEVEL SECURITY', r.table_name);
            EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON %I', r.table_name);
            EXECUTE format('CREATE POLICY tenant_isolation ON %I USING (%s) WITH CHECK (%s)', r.table_name, expr, expr);
            n := n + 1;
        END LOOP;
        -- The schools table itself: a school context sees only its own row.
        IF to_regclass('public.schools') IS NOT NULL THEN
            expr := 'current_setting(''app.bypass_rls'', true) = ''on'' OR id = NULLIF(current_setting(''app.school_id'', true), '''')::uuid';
            ALTER TABLE schools ENABLE ROW LEVEL SECURITY;
            ALTER TABLE schools FORCE ROW LEVEL SECURITY;
            DROP POLICY IF EXISTS tenant_isolation ON schools;
            EXECUTE format('CREATE POLICY tenant_isolation ON schools USING (%s) WITH CHECK (%s)', expr, expr);
            n := n + 1;
        END IF;
        RETURN n;
    END
    $fn$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212045316_Phase16_RowLevelSecurity') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261212045316_Phase16_RowLevelSecurity', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212051851_Phase16_TwoFactor') THEN
    ALTER TABLE users ADD two_factor_enabled boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212051851_Phase16_TwoFactor') THEN
    ALTER TABLE users ADD two_factor_enabled_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212051851_Phase16_TwoFactor') THEN
    ALTER TABLE users ADD two_factor_last_step bigint;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212051851_Phase16_TwoFactor') THEN
    ALTER TABLE users ADD two_factor_pending_secret character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212051851_Phase16_TwoFactor') THEN
    ALTER TABLE users ADD two_factor_recovery_hashes text[] NOT NULL DEFAULT ('{}'::text[]);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212051851_Phase16_TwoFactor') THEN
    ALTER TABLE users ADD two_factor_secret character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212051851_Phase16_TwoFactor') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261212051851_Phase16_TwoFactor', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212060512_Phase16_SecurityIndexes') THEN
    CREATE INDEX ix_otp_codes_code_hash ON otp_codes (code_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212060512_Phase16_SecurityIndexes') THEN
    CREATE INDEX ix_otp_codes_user_id_purpose_created_at ON otp_codes (user_id, purpose, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212060512_Phase16_SecurityIndexes') THEN
    CREATE INDEX ix_login_histories_created_at ON login_histories (created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212060512_Phase16_SecurityIndexes') THEN
    CREATE INDEX ix_login_histories_user_id_created_at ON login_histories (user_id, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212060512_Phase16_SecurityIndexes') THEN
    CREATE INDEX ix_audit_logs_school_id_created_at ON audit_logs (school_id, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212060512_Phase16_SecurityIndexes') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261212060512_Phase16_SecurityIndexes', '10.0.16');
    END IF;
END $EF$;
COMMIT;


-- ---------------------------------------------------------------------------
-- Phase 16: row-level security role and policies.
-- The API runs this itself at every start-up (after migrations). When the schema is applied by hand,
-- run it once as the database owner so the application role exists and every school table is covered.
-- ---------------------------------------------------------------------------
DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'erp_app') THEN
        CREATE ROLE "erp_app" NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
    END IF;
EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
END $$;
DO $$ BEGIN
    EXECUTE format('GRANT "erp_app" TO %I', current_user);
EXCEPTION WHEN others THEN NULL;
END $$;
GRANT USAGE ON SCHEMA public TO "erp_app";
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO "erp_app";
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO "erp_app";
SELECT erp_apply_rls();
