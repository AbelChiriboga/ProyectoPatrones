{
    'name': 'POS - Aprobación de ventas bloqueadas',
    'summary': 'Ventas del POS externo bloqueadas por regla de negocio (RN-09) y su desbloqueo por un administrador',
    'version': '20.0.1.0.0',
    'category': 'Sales/Point of Sale',
    'license': 'LGPL-3',
    'author': 'Proyecto Patrones de Software',
    'depends': ['point_of_sale'],
    'data': [
        'security/ir.access.csv',
        'views/pos_sale_block_views.xml',
    ],
    'installable': True,
    'application': False,
}
