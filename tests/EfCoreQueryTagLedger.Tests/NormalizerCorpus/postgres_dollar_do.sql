DO $$
BEGIN
    -- LEAK_plpgsql_comment
    RAISE NOTICE 'LEAK_notice %', $1;
END
$$
