def outer():
    def inner(a, b):
        return a if b else b
    return inner
