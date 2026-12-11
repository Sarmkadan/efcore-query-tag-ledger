SELECT `i`.`Id`, `i`.`Sku` FROM `Items` AS `i` WHERE `i`.`Id` IN (?, ?, ?) AND `i`.`Sku` <> 'LEAK'
