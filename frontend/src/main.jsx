import React from 'react'
import { createRoot } from 'react-dom/client'
import { MantineProvider, createTheme } from '@mantine/core'
import '@mantine/core/styles.css'
import App from './App.jsx'
import './styles.css'

const theme = createTheme({ primaryColor: 'blue', defaultRadius: 'md' })

createRoot(document.getElementById('root')).render(
  <React.StrictMode><MantineProvider theme={theme} defaultColorScheme="light"><App /></MantineProvider></React.StrictMode>
)
