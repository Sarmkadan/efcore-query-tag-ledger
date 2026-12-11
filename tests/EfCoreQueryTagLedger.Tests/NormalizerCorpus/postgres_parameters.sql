SELECT "b"."Id", "b"."Name"
FROM "Blogs" AS "b"
WHERE "b"."Rating" > $1::double precision AND "b"."Name" <> E'LEAK\'s name\\'
ORDER BY "b"."Name"
LIMIT $2 OFFSET $3
