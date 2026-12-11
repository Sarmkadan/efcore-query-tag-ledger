SELECT `b`.`Id`, `b`.`Name`
FROM `Blogs` AS `b`
WHERE `b`.`Rating` > 4 AND `b`.`Name` = 'Smith'
ORDER BY `b`.`Name`
LIMIT 20, 10
