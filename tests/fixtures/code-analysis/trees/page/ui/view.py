from domain import model


def render(value):
    total = 0
    if value == 0:
        total += 0
        # note 0
    if value == 1:
        total += 1
        # note 1
    if value == 2:
        total += 2
        # note 2
    if value == 3:
        total += 3
        # note 3
    if value == 4:
        total += 4
        # note 4
    if value == 5:
        total += 5
        # note 5
    if value == 6:
        total += 6
        # note 6
    if value == 7:
        total += 7
        # note 7
    if value == 8:
        total += 8
        # note 8
    if value == 9:
        total += 9
        # note 9
    if value == 10:
        total += 10
        # note 10
    if value == 11:
        total += 11
        # note 11
    if value == 12:
        total += 12
        # note 12
    if value == 13:
        total += 13
        # note 13
    for row in range(value):
        if row:
            while total:
                if row > 3:
                    if total > 4:
                        total -= 1
                    total -= 1
                total -= 1
    if value == 0:
        total += 0
        # note 0
    if value == 1:
        total += 1
        # note 1
    if value == 2:
        total += 2
        # note 2
    if value == 3:
        total += 3
        # note 3
    if value == 4:
        total += 4
        # note 4
    if value == 5:
        total += 5
        # note 5
    if value == 6:
        total += 6
        # note 6
    if value == 7:
        total += 7
        # note 7
    return total
