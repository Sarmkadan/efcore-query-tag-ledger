SELECT "b"."Id", "b"."Name"
FROM "Blogs" AS "b"
WHERE "b"."Id" = ANY(@__ids_0) OR "b"."Name" = ANY($1) /* LEAK */
ORDER BY "b"."Name"
