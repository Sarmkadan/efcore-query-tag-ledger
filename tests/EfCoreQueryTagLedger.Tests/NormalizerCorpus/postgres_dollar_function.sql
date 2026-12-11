CREATE FUNCTION "Blogs_Count"(min_rating integer) RETURNS bigint
    LANGUAGE sql
    AS $body$
    SELECT count(*) FROM "Blogs" WHERE "Rating" >= min_rating; -- LEAK_comment 'it''s' $1
    $body$;
