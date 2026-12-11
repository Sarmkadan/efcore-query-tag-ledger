SELECT "b"."Id", "b"."Name"
FROM "Blogs" AS "b"
WHERE "b"."Id" = ANY(@p0) OR "b"."Name" = ANY($2) /* other */
ORDER BY "b"."Name"
