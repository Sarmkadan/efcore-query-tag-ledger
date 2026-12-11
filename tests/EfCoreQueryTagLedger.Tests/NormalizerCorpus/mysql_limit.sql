SELECT `b`.`Id`, `b`.`Name`
FROM `Blogs` AS `b`
WHERE `b`.`Rating` > ? AND `b`.`Name` = 'O''Brien LEAK'
ORDER BY `b`.`Name`
LIMIT ?, ?
