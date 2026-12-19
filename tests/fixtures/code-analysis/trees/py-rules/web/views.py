from svc import api
from store import cache


def view():
    return api.handle()
