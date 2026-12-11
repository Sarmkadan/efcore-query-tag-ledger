SELECT "b"."Id", "b"."Name"
FROM "Blogs" AS "b"
WHERE "b"."Rating" > $11::double precision AND "b"."Name" <> E'other\'s'
ORDER BY "b"."Name"
LIMIT $4 OFFSET $5
