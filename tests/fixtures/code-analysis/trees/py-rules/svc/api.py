from core import base
from util import helpers
from store import repo
from web import views
from jobs import tasks


def handle():
    return base.base() + helpers.helper()
