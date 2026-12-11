SELECT `i`.`Id`, `i`.`Sku` FROM `Items` AS `i` WHERE `i`.`Id` IN (1, 2, 3, 4) AND `i`.`Sku` <> 'other'
